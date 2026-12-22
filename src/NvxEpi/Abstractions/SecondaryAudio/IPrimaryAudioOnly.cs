namespace NvxEpi.Abstractions.SecondaryAudio;

/// <summary>
/// A device that can be configured to only use the audio carried in its primary stream
/// and never select the secondary audio (NAX/AES67) stream
/// </summary>
public interface IPrimaryAudioOnly
{
    bool PrimaryAudioOnly { get; }
}
