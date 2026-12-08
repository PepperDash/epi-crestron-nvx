using NvxEpi.Abstractions;
using NvxEpi.Abstractions.SecondaryAudio;

namespace NvxEpi.Extensions;

public static class PrimaryAudioOnlyExtensions
{
    /// <summary>
    /// True if the device is configured to never select the secondary audio (NAX/AES67) stream
    /// </summary>
    public static bool IsPrimaryAudioOnly(this INvxDevice device)
    {
        return device is IPrimaryAudioOnly primaryAudioOnly && primaryAudioOnly.PrimaryAudioOnly;
    }
}
