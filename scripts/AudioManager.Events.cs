namespace Exosphere.Game;

using Godot;

/// <summary>One-shot events: synthesised bursts mixed into a voice of their own.</summary>
public partial class AudioManager
{
    // ── Event one-shot state (drained by _Process buffer fill) ────────────────
    private struct EventTone
    {
        public float Delay;       // seconds of travel to the listener before it starts
        public float Freq;        // Hz; 0 ⇒ noise burst (used for clunks)
        public float Remaining;   // seconds left to play
        public float Duration;    // total seconds (for the envelope)
        public float Amp;         // peak amplitude
        public float Phase;       // oscillator phase
        public bool  Active;
    }

    private EventTone _event;

    /// <summary>Peak of a full-strength event, relative to full scale.</summary>
    private const float EventPeak = 0.35f;

    // ── Event one-shots ────────────────────────────────────────────────────────
    private void FillEvent()
    {
        var pb = _eventPb;
        if (pb == null) return;
        float dt = 1f / MixRate;

        int frames = pb.GetFramesAvailable();
        for (int i = 0; i < frames; i++)
        {
            float s = 0f;
            if (_event.Delay > 0f)
            {
                _event.Delay -= dt;
            }
            else if (_event.Active && _event.Remaining > 0f)
            {
                // Attack/decay envelope (10 ms attack, linear decay) avoids clicks.
                float t       = _event.Duration - _event.Remaining;
                float attack  = Mathf.Clamp(t / 0.01f, 0f, 1f);
                float decay   = Mathf.Clamp(_event.Remaining / _event.Duration, 0f, 1f);
                float env     = attack * decay * _event.Amp * EventPeak;

                if (_event.Freq > 0f)
                {
                    _event.Phase += Mathf.Tau * _event.Freq / MixRate;
                    if (_event.Phase > Mathf.Tau) _event.Phase -= Mathf.Tau;
                    s = Mathf.Sin(_event.Phase) * env;
                }
                else
                {
                    s = _rng.RandfRange(-1f, 1f) * env;   // noise burst (clunk)
                }

                _event.Remaining -= dt;
                if (_event.Remaining <= 0f) _event.Active = false;
            }
            pb.PushFrame(new Vector2(s, s));
        }
    }

    /// <summary>Queues a sound the vehicle makes, which reaches the listener with its own delay.</summary>
    private void TriggerAtVehicle(float freq, float duration, float amp) =>
        Trigger(freq, duration, amp, (float)_soundDelay);

    /// <summary>Queues a procedural event tone (replaces any in-flight event).</summary>
    private void Trigger(float freq, float duration, float amp, float delay = 0f)
    {
        if (!_soundCarries) return;
        _event = new EventTone
        {
            Delay     = delay,
            Freq      = freq,
            Duration  = duration,
            Remaining = duration,
            Amp       = amp,
            Phase     = 0f,
            Active    = true,
        };
    }

    // ── Public event API (called from MissionManager) ─────────────────────────

    /// <summary>
    /// Plays a countdown beep. The final tick (<paramref name="secondsRemaining"/> == 0)
    /// is a higher, longer "ignition" tone.
    /// </summary>
    public void PlayCountdownTick(int secondsRemaining)
    {
        if (secondsRemaining <= 0)
            Trigger(880f, 0.55f, 0.6f);   // ignition: high, long
        else
            Trigger(440f, 0.12f, 0.45f);  // plain tick: short blip
    }

    /// <summary>Plays a swelling rumble cue at liftoff.</summary>
    public void PlayLiftoff() => TriggerAtVehicle(70f, 1.4f, 0.7f);

    /// <summary>Plays a stage-separation clunk + burst (short noise envelope).</summary>
    public void PlayStaging() => TriggerAtVehicle(0f, 0.5f, 0.7f);

    /// <summary>Short mid-tone callout when a deorbit / landing retro burn phase starts (C3).</summary>
    public void PlayRetroBurn() => TriggerAtVehicle(220f, 0.35f, 0.50f);

    /// <summary>Lower sustained tone for atmospheric entry interface (C3).</summary>
    public void PlayEntryInterface() => TriggerAtVehicle(165f, 0.70f, 0.55f);

    /// <summary>Plays the thud of the legs taking the vehicle's weight.</summary>
    public void PlayTouchdown() => TriggerAtVehicle(55f, 0.9f, 0.65f);

    /// <summary>Plays a broad noise burst for hard vehicle loss.</summary>
    public void PlayCrash() => TriggerAtVehicle(0f, 1.6f, 1.0f);
}
