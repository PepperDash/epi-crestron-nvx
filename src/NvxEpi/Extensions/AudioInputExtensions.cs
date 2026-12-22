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
        if (device.IsPrimaryAudioOnly())
        {
            device.LogWarning("Device is configured for primary stream audio only. Ignoring switch to 'SecondaryStream/DM NAX'");
            return;
        }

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
    /// Whether the device has been set to NAX audio, by the last command sent to it or, when none
    /// has been sent since the program started, by its own report.
    /// </summary>
    /// <remarks>
    /// The command comes first because not every model reports the setting: a DM-NVX-360 playing NAX
    /// audio has been seen never to report NAX as its configured source.
    /// </remarks>
    public static bool IsSetToNaxAudio(this INvxHardware device)
    {
        var control = device.Hardware.Control;

        return control.AudioSource == DmNvxControl.eAudioSource.DmNaxAudio
            || (control.AudioSource == DmNvxControl.eAudioSource.Automatic
                && control.AudioSourceFeedback == DmNvxControl.eAudioSource.DmNaxAudio);
    }

    /// <summary>
    /// Gets the id of the transmitter the device takes its streamed audio from: the secondary audio
    /// (NAX) transmitter for NAX audio, or the video transmitter for primary stream audio. Returns
    /// null for a local input.
    /// </summary>
    /// <remarks>
    /// A device set to NAX is on NAX whatever its active source says: for several seconds after a
    /// video switch the active source can read as the primary stream before returning to NAX.
    /// Otherwise the active source is read, since a configured source of Automatic resolves to
    /// whatever is actually playing. Some models report Automatic as the active source while audio
    /// follows video, so it is treated as primary stream audio.
    /// </remarks>
    public static int? GetStreamAudioSourceId(this INvxHardware device, int currentVideoId)
    {
        var source = device.IsSetToNaxAudio()
            ? DmNvxControl.eAudioSource.DmNaxAudio
            : device.Hardware.Control.ActiveAudioSourceFeedback;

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