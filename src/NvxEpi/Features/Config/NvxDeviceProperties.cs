using System;
using PepperDash.Core;
using PepperDash.Essentials.Core.Config;

namespace NvxEpi.Features.Config;

public class NvxDeviceProperties
{
    public static NvxDeviceProperties FromDeviceConfig(DeviceConfig config)
    {
        return config.Properties.ToObject<NvxDeviceProperties>();
    }

    public int DeviceId { get; set; }
    public ControlPropertiesConfig Control { get; set; }
    public NvxUsbProperties Usb { get; set; }
    public string Mode { get; set; }
    public string StreamUrl { get; set; }
    public string MulticastVideoAddress { get; set; }
    public string MulticastAudioAddress { get; set; }
    public string ParentDeviceKey { get; set; }
    public uint DomainId { get; set; }
    public string DefaultAudioInput { get; set; }
    public string DefaultVideoInput { get; set; }
    public bool EnableAutoRoute { get; set; }
    public bool DisableOutputOnNoStream { get; set; }
    public string DefaultMulticastSource { get; set; }
    public NvxEnableMatchingProperties EnableMatching { get; set; }

    /// <summary>
    /// Audio behavior for the endpoint. Valid values: "auto" (default) or "primaryOnly".
    /// "primaryOnly" restricts the device to the audio carried in its primary stream and
    /// never selects the secondary audio (NAX/AES67) stream.
    /// </summary>
    public string AudioMode { get; set; }
}

public class NvxEnableMatchingProperties
{
    public string DefaultGateway { get; set; }
}

public class NvxMockDeviceProperties : BaseStreamingDeviceProperties
{
    public int DeviceId { get; set; }

    public string Mode { get; set; }

    public bool IncludeInMatrixRouting { get; set; }

    public NvxUsbProperties Usb { get; set; }

    /// <summary>A transmitter's starting video sync (its HDMI input has a signal). Defaults to true: a bench
    /// source counts as connected. A receiver's sync follows the stream routed to it.</summary>
    public bool? SyncDetected { get; set; }
}

internal static class NvxDevicePropertiesExt
{
    public const string AutoAudioMode = "auto";
    public const string PrimaryOnlyAudioMode = "primaryOnly";

    /// <summary>
    /// True if audioMode is unset or one of the supported values
    /// </summary>
    public static bool IsValidAudioMode(this NvxDeviceProperties props)
    {
        return string.IsNullOrEmpty(props.AudioMode) ||
                    props.AudioMode.Equals(AutoAudioMode, StringComparison.OrdinalIgnoreCase) ||
                    props.AudioMode.Equals(PrimaryOnlyAudioMode, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsPrimaryAudioOnly(this NvxDeviceProperties props)
    {
        return !string.IsNullOrEmpty(props.AudioMode) &&
                    props.AudioMode.Equals(PrimaryOnlyAudioMode, StringComparison.OrdinalIgnoreCase);
    }

    public static bool DeviceIsTransmitter(this NvxDeviceProperties props)
    {
        return !string.IsNullOrEmpty(props.Mode) &&
                    props.Mode.Equals("tx", StringComparison.OrdinalIgnoreCase);
    }

    public static bool DeviceIsTransmitter(this NvxMockDeviceProperties props)
    {
        return !string.IsNullOrEmpty(props.Mode) &&
                    props.Mode.Equals("tx", StringComparison.OrdinalIgnoreCase);
    }
}

public class NvxUsbProperties
{
    public string Mode { get; set; }
    public string Default { get; set; }
    public bool FollowVideo { get; set; }
    public bool IsLayer3 { get; set; }
}