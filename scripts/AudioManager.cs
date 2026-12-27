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
///   • Engine roar — turbulence and crackle (<see cref="RocketNoiseSynth"/>) that the air carries from the
///     plume to the listener, who stands at the camera. The ground camera hears it late and Doppler shifted
///     (<see cref="RetardedSource"/>).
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
    private readonly RocketNoiseSynth _roarSynth =
        new(MixRate, (uint)System.Random.Shared.Next(), LaunchAcoustics.AudibleFloorHz);
    private readonly RocketNoiseSynth _structureSynth =
        new(MixRate, (uint)System.Random.Shared.Next(), LaunchAcoustics.AudibleFloorHz);
    private NoiseSource _noise = new((uint)System.Random.Shared.Next());

    // A fill is written here and pushed whole; a call into the engine per sample costs more than the sample.
    private readonly float[] _samples = new float[8192];
    private readonly Vector2[] _frames = new Vector2[8192];

    // One-pole filter memories.
    private float _ambLpA, _ambLpB;      // deep ambient rumble filter
    private float _aeroLp;               // splits airflow noise into dull body / shear top
    private float _plasmaLpA, _plasmaLpB; // cascaded low-pass for the plasma roar
    private float _plasmaCrackle;        // decaying envelope for sparse ionisation pops
    private float _buffetEnv;            // smoothed random envelope driving the shake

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
        _structureSynth.Tune(Soundscape.StructurePeakHz, Soundscape.StructureCornerHz, shockShare: 0.0);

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

        // Timbre moves more slowly than level so the Mach sweep glides instead of stepping.
        _aeroBright = Mathf.Lerp(_aeroBright, _sampledBrightness, 1f - Mathf.Exp(-delta * 2f));
    }

    /// <summary>Approaches the target, and reaches silence instead of only nearing it.</summary>
    private static float Glide(float level, double target, float blend) =>
        target <= 0.0 && level < 1e-5f ? 0f : Mathf.Lerp(level, (float)target, blend);

    /// <summary>Samples a voice can take now, at most one fill.</summary>
    private int Room(AudioStreamGeneratorPlayback? playback) =>
        playback == null ? 0 : System.Math.Min(playback.GetFramesAvailable(), _samples.Length);

    /// <summary>Sends the first samples of the fill to a voice, the same to both ears.</summary>
    private void Push(AudioStreamGeneratorPlayback? playback, int count)
    {
        if (playback == null || count == 0) return;
        for (int i = 0; i < count; i++) _frames[i] = new Vector2(_samples[i], _samples[i]);
        playback.PushBuffer(new System.ReadOnlySpan<Vector2>(_frames, 0, count));
    }

    // ── Engine roar, through the air ───────────────────────────────────────────
    private void FillEngineSl()
    {
        int count = Room(_engineSlPb);
        _roarSynth.Fill(_samples.AsSpan(0, count), _engineLevel);
        Push(_engineSlPb, count);
    }

    // ── Engine rumble, through the structure ───────────────────────────────────
    private void FillEngineVac()
    {
        int count = Room(_engineVacPb);
        _structureSynth.Fill(_samples.AsSpan(0, count), _structureLevel);
        Push(_engineVacPb, count);
    }

    // ── Aerodynamic airflow + re-entry plasma ─────────────────────────────────
    private void FillAero()
    {
        int count = Room(_aeroPb);
        if (_airflowLevel == 0f && _plasmaLevel == 0f)
        {
            _samples.AsSpan(0, count).Clear();
            Push(_aeroPb, count);
            return;
        }
        for (int i = 0; i < count; i++)
        {
            // ── Airflow: split one noise source into a dull body and a shear top, then
            // crossfade by Mach. Subsonic flight rushes; hypersonic flight hisses.
            float noise = _noise.Next();
            _aeroLp += 0.08f * (noise - _aeroLp);
            float dull  = _aeroLp * 8.5f;
            float shear = (noise - _aeroLp) * 1.84f;
            float airflow = Mathf.Lerp(dull, shear, _aeroBright) * _airflowLevel;

            // ── Plasma: deep filtered roar with sparse ionisation crackle on top.
            float pn = _noise.Next();
            _plasmaLpA += 0.05f * (pn         - _plasmaLpA);
            _plasmaLpB += 0.10f * (_plasmaLpA - _plasmaLpB);
            float roar = _plasmaLpB * 7f;

            if (_noise.Next() > 0.9984f) _plasmaCrackle = _noise.Next();
            _plasmaCrackle *= 0.9985f;   // exponential decay of each pop

            _plasmaSubPhase += Mathf.Tau * 46f / MixRate;
            if (_plasmaSubPhase > Mathf.Tau) _plasmaSubPhase -= Mathf.Tau;
            float sub = Mathf.Sin(_plasmaSubPhase) * 0.30f;

            float plasma = (roar + sub + _plasmaCrackle * 0.5f) * 1.75f * _plasmaLevel;

            // ── Buffet: a slow random envelope plus a ~17 Hz shake, modulating both.
            // Depth is zero in smooth flow, so this costs nothing outside the rough bits.
            _buffetEnv += 0.004f * (Mathf.Abs(_noise.Next()) - _buffetEnv);
            _buffetPhase += Mathf.Tau * 17f / MixRate;
            if (_buffetPhase > Mathf.Tau) _buffetPhase -= Mathf.Tau;
            float shake = 0.5f + 0.5f * Mathf.Sin(_buffetPhase);
            float am = 1f - _buffetDepth * (0.55f * _buffetEnv + 0.45f * shake);

            float s = (airflow + plasma) * am;
            _samples[i] = s;
        }
        Push(_aeroPb, count);
    }

    // ── Ambient pad ────────────────────────────────────────────────────────────
    private void FillAmbient()
    {
        int count = Room(_ambientPb);
        for (int i = 0; i < count; i++)
        {
            // Very low filtered noise ⇒ wind/pad rumble, or the fans of a cabin.
            float noise = _noise.Next();
            _ambLpA += 0.04f * (noise  - _ambLpA);
            _ambLpB += 0.08f * (_ambLpA - _ambLpB);

            // Wind comes and goes; fans do not.
            _ambPhase += Mathf.Tau * 0.13f / MixRate;
            if (_ambPhase > Mathf.Tau) _ambPhase -= Mathf.Tau;
            float swell = _sampledGusts ? 1f + 0.4f * Mathf.Sin(_ambPhase) : 1f;

            float s = _ambLpB * 14.4f * swell * _ambienceLevel;
            _samples[i] = s;
        }
        Push(_ambientPb, count);
    }
}
