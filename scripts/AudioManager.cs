namespace Exosphere.Game;

using Godot;
using Exosphere.Simulation;
using Exosphere.Simulation.Acoustics;

/// <summary>
/// Procedurally synthesised audio for the whole flight. No sound files are shipped: every voice is
/// generated at runtime into an <see cref="AudioStreamGenerator"/>.
///
/// Every continuous voice has a sound pressure at the listener, worked out from the simulation in
/// AudioManager.Levels.cs, and one curve turns the sum into a signal level
/// (<see cref="LaunchAcoustics.PlaybackDbFs"/>), so loudness follows thrust, exhaust speed and distance:
///
///   • Engine roar — what the air carries from the plume to the listener, who stands at the camera. The
///     ground camera hears it late and Doppler shifted (<see cref="RetardedSource"/>).
///   • Structure-borne rumble — what the airframe conducts to the hull and cabin views.
///   • Airflow — boundary-layer noise from dynamic pressure, brighter with Mach, loudest at Max-Q.
///   • Re-entry roar — gated on the same convective heat flux as the fireball.
///   • Buffet — amplitude modulation of the last two through the transonic band and under load.
///   • Ambience — wind and pad outside, fans and pumps in the cabin.
///
/// Outside in vacuum all of them are exactly zero (<see cref="Soundscape"/>).
///
/// One-shot events live in AudioManager.Events.cs. All voices keep their filter state between buffers,
/// so fills join without clicks, and the fill path allocates nothing.
/// </summary>
[GlobalClass]
public partial class AudioManager : Node
{
    /// <summary>Global access point, set in <see cref="_Ready"/>.</summary>
    public static AudioManager? Instance { get; private set; }

    // Flight→flight scene reloads (checkpoint revert) must not leave a freed node behind.
    public override void _ExitTree()
    {
        if (ReferenceEquals(Instance, this)) Instance = null;
    }

    // ── Generator configuration ───────────────────────────────────────────────
    private const float MixRate     = 44100f;
    private const float BufferLen   = 0.1f;     // seconds; small for low latency

    // ── Continuous voices ─────────────────────────────────────────────────────
    private AudioStreamPlayer? _engineSlPlayer;
    private AudioStreamPlayer? _engineVacPlayer;
    private AudioStreamPlayer? _aeroPlayer;
    private AudioStreamPlayer? _ambientPlayer;
    private AudioStreamPlayer? _eventPlayer;

    private AudioStreamGeneratorPlayback? _engineSlPb;
    private AudioStreamGeneratorPlayback? _engineVacPb;
    private AudioStreamGeneratorPlayback? _aeroPb;
    private AudioStreamGeneratorPlayback? _ambientPb;
    private AudioStreamGeneratorPlayback? _eventPb;

    // ── Persistent synthesis state (keeps buffers continuous) ─────────────────
    private readonly RandomNumberGenerator _rng = new();

    // One-pole filter memories.
    private float _slLpA, _slLpB;        // cascaded low-pass for the SL roar
    private float _slCrackleLp;          // smoothed amplitude-modulation envelope
    private float _vacLpA, _vacLpB;      // cascaded low-pass for the structure-borne rumble
    private float _ambLpA, _ambLpB;      // deep ambient rumble filter
    private float _aeroLp;               // splits airflow noise into dull body / shear top
    private float _plasmaLpA, _plasmaLpB; // cascaded low-pass for the plasma roar
    private float _plasmaCrackle;        // decaying envelope for sparse ionisation pops
    private float _buffetEnv;            // smoothed random envelope driving the shake

    private float _slPhase;              // sub-oscillator phase for the roar body
    private float _vacRingPhase;         // metallic hull resonance for the structure path
    private float _ambPhase;             // slow swell phase for the ambient pad
    private float _plasmaSubPhase;       // sub-bass body under the plasma roar
    private float _buffetPhase;          // low-frequency shake carried in the buffet AM

    // Amplitudes of the unit-rms voices, smoothed in _Process towards the sampled ones.
    private float _engineLevel, _structureLevel, _airflowLevel, _plasmaLevel, _ambienceLevel;
    private float _aeroBright;           // 0 = subsonic rush, 1 = hypersonic shear hiss
    private float _buffetDepth;          // 0 = smooth flow, 1 = heavy shake

    // ──────────────────────────────────────────────────────────────────────────
    public override void _Ready()
    {
        Instance = this;
        _rng.Randomize();

        SetupBuses();

        _engineSlPlayer  = MakeGeneratorPlayer("EngineSL",  "Engine3D");
        _engineVacPlayer = MakeGeneratorPlayer("EngineVac", "Engine3D");
        _aeroPlayer      = MakeGeneratorPlayer("Aero",      "Aero");
        _ambientPlayer   = MakeGeneratorPlayer("Ambient",   "Ambient");
        _eventPlayer     = MakeGeneratorPlayer("Event",     "UI");

        // Playback handles become valid only after Play() has been called.
        _engineSlPb  = _engineSlPlayer.GetStreamPlayback()  as AudioStreamGeneratorPlayback;
        _engineVacPb = _engineVacPlayer.GetStreamPlayback() as AudioStreamGeneratorPlayback;
        _aeroPb      = _aeroPlayer.GetStreamPlayback()      as AudioStreamGeneratorPlayback;
        _ambientPb   = _ambientPlayer.GetStreamPlayback()   as AudioStreamGeneratorPlayback;
        _eventPb     = _eventPlayer.GetStreamPlayback()     as AudioStreamGeneratorPlayback;
    }

    /// <summary>Sets the Master bus to the player's volume.</summary>
    public static void ApplyVolume() =>
        AudioServer.SetBusVolumeDb(0, Mathf.LinearToDb(UserInterfaceSettings.SoundVolume));

    /// <summary>Creates the SFX/Music bus tree if it is not already present.</summary>
    private static void SetupBuses()
    {
        ApplyVolume();
        EnsureBus("SFX",     "Master");
        int sfx = AudioServer.GetBusIndex("SFX");
        if (AudioServer.GetBusEffectCount(sfx) == 0)
            AudioServer.AddBusEffect(sfx, new AudioEffectHardLimiter { CeilingDb = -1f });
        EnsureBus("Engine3D", "SFX");
        EnsureBus("Aero",     "SFX");
        EnsureBus("UI",       "SFX");
        EnsureBus("Ambient",  "SFX");
        EnsureBus("Music",    "Master");
    }

    private static void EnsureBus(string name, string sendTo)
    {
        if (AudioServer.GetBusIndex(name) != -1) return;
        int idx = AudioServer.BusCount;
        AudioServer.AddBus(idx);
        AudioServer.SetBusName(idx, name);
        AudioServer.SetBusSend(idx, sendTo);
    }

    /// <summary>Builds an <see cref="AudioStreamPlayer"/> backed by a fresh generator and starts it.</summary>
    private AudioStreamPlayer MakeGeneratorPlayer(string name, string bus)
    {
        var gen = new AudioStreamGenerator
        {
            MixRate      = MixRate,
            BufferLength = BufferLen,
        };
        var player = new AudioStreamPlayer
        {
            Name      = name,
            Stream    = gen,
            Autoplay  = false,
            VolumeDb  = 0f,
            Bus       = AudioServer.GetBusIndex(bus) != -1 ? bus : "Master",
        };
        AddChild(player);
        player.Play();   // start the generator so a playback handle exists
        return player;
    }

    // ──────────────────────────────────────────────────────────────────────────
    public override void _Process(double delta)
    {
        UpdateLevels((float)delta);
        FillEngineSl();
        FillEngineVac();
        FillAero();
        FillAmbient();
        FillEvent();
    }

    /// <summary>Samples the flight at 20 Hz and glides every voice towards its new level.</summary>
    private void UpdateLevels(float delta)
    {
        var bridge = SimulationBridge.Instance;
        var vessel = bridge?.ActiveVessel;
        var universe = bridge?.Universe;
        _physicsSampleTimer -= System.Math.Max(0.0, delta);
        if (_physicsSampleTimer <= 0.0
            || !ReferenceEquals(vessel, _sampledVessel)
            || !ReferenceEquals(universe, _sampledUniverse))
        {
            _physicsSampleTimer = PhysicsSamplePeriodSeconds;
            _sampledVessel = vessel;
            _sampledUniverse = universe;
            SampleAudioLevels(vessel, universe);
        }

        float k = 1f - Mathf.Exp(-delta * 8f);
        _engineLevel    = Glide(_engineLevel,    _sampled.Gain(_sampled.Engine),    k);
        _structureLevel = Glide(_structureLevel, _sampled.Gain(_sampled.Structure), k);
        _airflowLevel   = Glide(_airflowLevel,   _sampled.Gain(_sampled.Airflow),   k);
        _plasmaLevel    = Glide(_plasmaLevel,    _sampled.Gain(_sampled.Plasma),    k);
        _ambienceLevel  = Glide(_ambienceLevel,  _sampled.Gain(_sampled.Ambience),  k);
        _buffetDepth    = Mathf.Lerp(_buffetDepth, _sampledBuffetDepth, k);
        if (_engineSlPlayer != null)
            _engineSlPlayer.PitchScale = Mathf.Lerp(_engineSlPlayer.PitchScale, _sampledDoppler, k);

        // Timbre moves more slowly than level so the Mach sweep glides instead of stepping.
        _aeroBright = Mathf.Lerp(_aeroBright, _sampledBrightness, 1f - Mathf.Exp(-delta * 2f));
    }

    /// <summary>Approaches the target, and reaches silence instead of only nearing it.</summary>
    private static float Glide(float level, double target, float blend) =>
        target <= 0.0 && level < 1e-5f ? 0f : Mathf.Lerp(level, (float)target, blend);

    // ── Sea-level engine roar ──────────────────────────────────────────────────
    private void FillEngineSl()
    {
        var pb = _engineSlPb;
        if (pb == null) return;

        int frames = pb.GetFramesAvailable();
        for (int i = 0; i < frames; i++)
        {
            // White noise → cascaded one-pole low-pass ⇒ ~60–400 Hz body.
            float noise = _rng.RandfRange(-1f, 1f);
            _slLpA += 0.12f * (noise  - _slLpA);
            _slLpB += 0.20f * (_slLpA - _slLpB);
            float body = _slLpB * 6f;

            // Low sub-rumble sine for chest weight (~38 Hz).
            _slPhase += Mathf.Tau * 38f / MixRate;
            if (_slPhase > Mathf.Tau) _slPhase -= Mathf.Tau;
            float sub = Mathf.Sin(_slPhase) * 0.35f;

            // Crackle: smoothed rectified noise modulates amplitude.
            float crk = Mathf.Abs(_rng.RandfRange(-1f, 1f));
            _slCrackleLp += 0.08f * (crk - _slCrackleLp);
            float am = 0.65f + 0.55f * _slCrackleLp;

            float s = (body + sub) * am * 1.46f * _engineLevel;
            pb.PushFrame(new Vector2(s, s));
        }
    }

    // ── Structure-borne engine rumble (the vacuum path) ───────────────────────
    private void FillEngineVac()
    {
        var pb = _engineVacPb;
        if (pb == null) return;

        int frames = pb.GetFramesAvailable();
        for (int i = 0; i < frames; i++)
        {
            // With no air to carry it, the roar reaches the crew only by conduction
            // through the airframe. A hull is a low-pass filter: the bright top of the
            // spectrum never makes it, so this is a dull rumble, not an open-air hiss.
            float noise = _rng.RandfRange(-1f, 1f);
            _vacLpA += 0.09f * (noise   - _vacLpA);
            _vacLpB += 0.15f * (_vacLpA - _vacLpB);
            float body = _vacLpB * 5.5f;

            // A faint metallic resonance is the one thing the structure does add.
            _vacRingPhase += Mathf.Tau * 210f / MixRate;
            if (_vacRingPhase > Mathf.Tau) _vacRingPhase -= Mathf.Tau;
            float ring = Mathf.Sin(_vacRingPhase) * 0.12f;

            float s = (body + ring) * 1.80f * _structureLevel;
            pb.PushFrame(new Vector2(s, s));
        }
    }

    // ── Aerodynamic airflow + re-entry plasma ─────────────────────────────────
    private void FillAero()
    {
        var pb = _aeroPb;
        if (pb == null) return;

        int frames = pb.GetFramesAvailable();
        for (int i = 0; i < frames; i++)
        {
            // ── Airflow: split one noise source into a dull body and a shear top, then
            // crossfade by Mach. Subsonic flight rushes; hypersonic flight hisses.
            float noise = _rng.RandfRange(-1f, 1f);
            _aeroLp += 0.08f * (noise - _aeroLp);
            float dull  = _aeroLp * 8.5f;
            float shear = (noise - _aeroLp) * 1.84f;
            float airflow = Mathf.Lerp(dull, shear, _aeroBright) * _airflowLevel;

            // ── Plasma: deep filtered roar with sparse ionisation crackle on top.
            float pn = _rng.RandfRange(-1f, 1f);
            _plasmaLpA += 0.05f * (pn         - _plasmaLpA);
            _plasmaLpB += 0.10f * (_plasmaLpA - _plasmaLpB);
            float roar = _plasmaLpB * 7f;

            if (_rng.Randf() > 0.9992f) _plasmaCrackle = _rng.RandfRange(-1f, 1f);
            _plasmaCrackle *= 0.9985f;   // exponential decay of each pop

            _plasmaSubPhase += Mathf.Tau * 46f / MixRate;
            if (_plasmaSubPhase > Mathf.Tau) _plasmaSubPhase -= Mathf.Tau;
            float sub = Mathf.Sin(_plasmaSubPhase) * 0.30f;

            float plasma = (roar + sub + _plasmaCrackle * 0.5f) * 1.75f * _plasmaLevel;

            // ── Buffet: a slow random envelope plus a ~17 Hz shake, modulating both.
            // Depth is zero in smooth flow, so this costs nothing outside the rough bits.
            _buffetEnv += 0.004f * (Mathf.Abs(_rng.RandfRange(-1f, 1f)) - _buffetEnv);
            _buffetPhase += Mathf.Tau * 17f / MixRate;
            if (_buffetPhase > Mathf.Tau) _buffetPhase -= Mathf.Tau;
            float shake = 0.5f + 0.5f * Mathf.Sin(_buffetPhase);
            float am = 1f - _buffetDepth * (0.55f * _buffetEnv + 0.45f * shake);

            float s = (airflow + plasma) * am;
            pb.PushFrame(new Vector2(s, s));
        }
    }

    // ── Ambient pad ────────────────────────────────────────────────────────────
    private void FillAmbient()
    {
        var pb = _ambientPb;
        if (pb == null) return;

        int frames = pb.GetFramesAvailable();
        for (int i = 0; i < frames; i++)
        {
            // Very low filtered noise ⇒ wind/pad rumble, or the fans of a cabin.
            float noise = _rng.RandfRange(-1f, 1f);
            _ambLpA += 0.04f * (noise  - _ambLpA);
            _ambLpB += 0.08f * (_ambLpA - _ambLpB);

            // Wind comes and goes; fans do not.
            _ambPhase += Mathf.Tau * 0.13f / MixRate;
            if (_ambPhase > Mathf.Tau) _ambPhase -= Mathf.Tau;
            float swell = _sampledGusts ? 1f + 0.4f * Mathf.Sin(_ambPhase) : 1f;

            float s = _ambLpB * 14.4f * swell * _ambienceLevel;
            pb.PushFrame(new Vector2(s, s));
        }
    }
}
