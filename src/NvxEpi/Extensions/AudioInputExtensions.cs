using Crestron.SimplSharpPro.DM.Streaming;
using NvxEpi.Abstractions;
using NvxEpi.Abstractions.Hardware;
using NvxEpi.Abstractions.InputSwitching;
using NvxEpi.Abstractions.SecondaryAudio;
using PepperDash.Core.Logging;

namespace NvxEpi.Extensions;

public static class AudioInputExtensions
{
    /// <summary>
    /// Sets the audio input based on a ushort value
    /// </summary>
    /// <param name="device">The audio input device</param>
    /// <param name="input">The input number</param>
    public static void SetAudioInput(this ICurrentAudioInput device, ushort input)
    {
        switch (input)
        {
            case 1:
                device.SetAudioToHdmiInput1();
                break;
            case 2:
                device.SetAudioToHdmiInput2();
                break;
            case 3:
                device.SetAudioToInputAnalog();
                break;
            case 4:
                device.SetAudioToPrimaryStreamAudio();
                break;
            case 5:
                device.SetAudioToSecondaryStreamAudio();
                break;
            case 99:
                device.SetAudioToInputAutomatic();
                break;
        }
    }

    public static void SetAudioToHdmiInput1(this ICurrentAudioInput device)
    {
        device.LogDebug("Switching Audio Input to: 'Hdmi1'");
        device.Hardware.Control.AudioSource = DmNvxControl.eAudioSource.Input1;
    }

    public static void SetAudioToHdmiInput2(this ICurrentAudioInput device)
    {
        device.LogDebug("Switching Audio Input to: 'Hdmi2'");
        device.Hardware.Control.AudioSource = DmNvxControl.eAudioSource.Input2;
    }

    public static void SetAudioToInputAnalog(this ICurrentAudioInput device)
    {
        device.LogDebug("Switching Audio Input to: 'Analog'");
        device.Hardware.Control.AudioSource = DmNvxControl.eAudioSource.AnalogAudio;
    }

    public static void SetAudioToPrimaryStreamAudio(this ICurrentAudioInput device)
    {
        device.LogDebug("Switching Audio Input to: 'PrimaryStream'");
        device.Hardware.Control.AudioSource = DmNvxControl.eAudioSource.PrimaryStreamAudio;
    }

    public static void SetAudioToSecondaryStreamAudio(this ICurrentAudioInput device)
    {
        device.LogDebug("Switching Audio Input to: 'SecondaryStream/DM NAX'");
        device.Hardware.Control.AudioSource = DmNvxControl.eAudioSource.DmNaxAudio;
    }

    public static void SetAudioToInputAutomatic(this ICurrentAudioInput device)
    {
        device.LogDebug("Switching Audio Input to: 'Automatic'");
        device.Hardware.Control.AudioSource = DmNvxControl.eAudioSource.Automatic;
    }

    public static bool AudioInputIsLocal(INvxDeviceWithHardware device)
    {
        if (device.Hardware.Control.ActiveAudioSourceFeedback == DmNvxControl.eAudioSource.AnalogAudio)
            return true;
        if (device.Hardware.Control.ActiveAudioSourceFeedback == DmNvxControl.eAudioSource.Input1)
            return true;

        return device.Hardware.Control.ActiveAudioSourceFeedback == DmNvxControl.eAudioSource.Input2;
    }

    /// <summary>
    /// Gets the id of the transmitter the device takes its streamed audio from: the secondary audio
    /// (NAX) transmitter for NAX audio, or the video transmitter for primary stream audio. Returns
    /// null for a local input.
    /// </summary>
    /// <remarks>
    /// A device configured for NAX is on NAX whatever its active source says: for several seconds
    /// after a video switch the active source can read as the primary stream before returning to
    /// NAX. Otherwise the active source is read, since a configured source of Automatic resolves to
    /// whatever is actually playing. Some models report Automatic as the active source while audio
    /// follows video, so it is treated as primary stream audio.
    /// </remarks>
    public static int? GetStreamAudioSourceId(this INvxHardware device, int currentVideoId)
    {
        var control = device.Hardware.Control;

        var source = control.AudioSourceFeedback == DmNvxControl.eAudioSource.DmNaxAudio
            ? DmNvxControl.eAudioSource.DmNaxAudio
            : control.ActiveAudioSourceFeedback;

        switch (source)
        {
            case DmNvxControl.eAudioSource.PrimaryStreamAudio:
            case DmNvxControl.eAudioSource.Automatic:
                return currentVideoId;
            case DmNvxControl.eAudioSource.DmNaxAudio:
                return device is ICurrentSecondaryAudioStream secondaryAudio
                    ? secondaryAudio.CurrentSecondaryAudioStreamId.IntValue
                    : null;
            default:
                return null;
        }
    }
}