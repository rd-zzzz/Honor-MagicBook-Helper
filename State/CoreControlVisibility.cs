namespace HonorMagicBookHelper;

// Default state is permissive while the first sensor request is outstanding.
internal readonly record struct CoreControlVisibility(bool HideCharge, bool HideLevel, bool HideTimeout)
{
    internal bool ShowCharge => !HideCharge;
    internal bool ShowLevel => !HideLevel;
    internal bool ShowTimeout => !HideTimeout;
}

// The existing identity-bound registry record supplies the latest sample on startup.
// Remember conflicting successes in memory only. Never use this UI cache to authorize writes.
internal sealed class CoreControlCache
{
    private readonly Lock _gate = new();
    private string? _identity;
    private DateTime _charge, _level, _timeout;
    private DateTime _latest;

    internal static bool IsCurrent(DateTime? sampled, DateTime now)
        => sampled is { } time && time <= now && now - time < TimeSpan.FromHours(24);

    internal CoreControlVisibility Evaluate(HardwareCapabilities caps, DateTime now,
        bool retainCharge, bool retainLevel, bool retainTimeout)
    {
        lock (_gate)
        {
            if (_identity != caps.Fingerprint)
            {
                _identity = caps.Fingerprint;
                _charge = _level = _timeout = _latest = default;
            }
            if (_latest > now)
                _charge = _level = _timeout = _latest = default;
            if (!IsCurrent(caps.SampledAtUtc, now) || caps.SampledAtUtc < _latest)
                return default;
            _latest = caps.SampledAtUtc!.Value;
            bool Hide(HardwareFeature feature, ref DateTime lastSuccess, bool retain)
            {
                var read = caps.Get(feature).Read;
                if (read == HardwareCapabilityState.Supported)
                    lastSuccess = _latest;
                return !retain && read == HardwareCapabilityState.Unsupported && !IsCurrent(lastSuccess, now);
            }

            return new(Hide(HardwareFeature.BatteryThresholds, ref _charge, retainCharge),
                Hide(HardwareFeature.KeyboardBacklightFixed, ref _level, retainLevel),
                Hide(HardwareFeature.KeyboardBacklightTimeout, ref _timeout, retainTimeout));
        }
    }
}
