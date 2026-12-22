using System;
using Crestron.SimplSharpPro.DM.Streaming;
using NvxEpi.Features.Config;
using PepperDash.Core;

namespace NvxEpi.Services.Utilities;

public static class DeviceDefaults
{
    public static void SetTxDefaults(this DmNvxBaseClass device, NvxDeviceProperties props)
    {
        if (device is not DmNvxE3x && device is not DmNvxE10E20Base)
        {
            device.Control.DeviceMode = eDeviceMode.Transmitter;
        }

        device.Control.EnableAutomaticInitiation();
        if (!string.IsNullOrEmpty(props.MulticastVideoAddress))
        {
            Debug.LogInformation("Setting multicast Video Address to {multicastVideoAddress}", props.MulticastVideoAddress);
            device.Control.MulticastAddress.StringValue = props.MulticastVideoAddress;
        }

        SetDefaultInputsFromConfig(device, props);
        device.SetTxAudioDefaults(props);
    }

    private static void SetDefaultInputsFromConfig(DmNvxBaseClass device, NvxDeviceProperties props)
    {
        if (!string.IsNullOrEmpty(props.DefaultVideoInput))
        {
            try
            {
                device.Control.VideoSource =
                    (eSfpVideoSourceTypes)Enum.Parse(typeof(eSfpVideoSourceTypes), props.DefaultVideoInput, true);
            }
            catch (Exception ex)
            {
                Debug.LogError("Cannot set device to video input:{input} | {message}", props.DefaultVideoInput, ex.Message);
                Debug.LogDebug(ex, "Stack trace: ");
            }
        }

        if (!string.IsNullOrEmpty(props.DefaultAudioInput))
        {
            try
            {
                var audioSource = (DmNvxControl.eAudioSource)
                    Enum.Parse(typeof(DmNvxControl.eAudioSource), props.DefaultAudioInput, true);

                if (audioSource == DmNvxControl.eAudioSource.DmNaxAudio && props.IsPrimaryAudioOnly())
                {
                    Debug.LogError(
                        "Default audio input {input} conflicts with audioMode {audioMode}, ignoring default audio input",
                        props.DefaultAudioInput,
                        props.AudioMode);
                }
                else
                {
                    device.Control.AudioSource = audioSource;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("Cannot set device to audio input:{input} | {message}", props.DefaultAudioInput, ex.Message);
                Debug.LogDebug(ex, "Stack trace: ");
            }
        }
    }

    public static void SetRxDefaults(this DmNvxBaseClass device, NvxDeviceProperties props)
    {
        if (device is not DmNvxD3x)
        {
            device.Control.DeviceMode = eDeviceMode.Receiver;
        }

        device.Control.EnableAutomaticInitiation();
        SetDefaultInputsFromConfig(device, props);
        device.SetRxAudioDefaults(props);
    }

    public static void SetTxAudioDefaults(this DmNvxBaseClass device, NvxDeviceProperties props)
    {
        if (props.IsPrimaryAudioOnly())
        {
            DisableSecondaryAudio(device);
            return;
        }

        if (device.DmNaxRouting != null)
        {
            device.DmNaxRouting.DmNaxReceive.EnableAutomaticInitiation();
            device.DmNaxRouting.DmNaxTransmit.EnableAutomaticInitiation();

            if (!string.IsNullOrEmpty(props.MulticastAudioAddress))
            {
                //For a TX, multicast audio address is optional, if it isn't defined it will auto generate from the video multicast address +1
                device.DmNaxRouting.SecondaryAudioMode = DmNvxBaseClass.DmNvx35xSecondaryAudio.eSecondaryAudioMode.Manual;
                device.DmNaxRouting.DmNaxTransmit.MulticastAddress.StringValue = props.MulticastAudioAddress;
            }
            else
            {
                device.DmNaxRouting.SecondaryAudioMode = DmNvxBaseClass.DmNvx35xSecondaryAudio.eSecondaryAudioMode.Automatic;
            }
        }
        if (device.SecondaryAudio != null)
        {
            device.SecondaryAudio.EnableAutomaticInitiation();
            if (!string.IsNullOrEmpty(props.MulticastAudioAddress))
            {
                //For a TX, multicast audio address is optional, if it isn't defined it will auto generate from the video multicast address +1
                device.SecondaryAudio.SecondaryAudioMode = DmNvxBaseClass.DmNvx35xSecondaryAudio.eSecondaryAudioMode.Manual;
                device.SecondaryAudio.MulticastAddress.StringValue = props.MulticastAudioAddress;
            }
            else
            {
                device.SecondaryAudio.SecondaryAudioMode = DmNvxBaseClass.DmNvx35xSecondaryAudio.eSecondaryAudioMode.Automatic;
            }
        }
    }

    public static void SetRxAudioDefaults(this DmNvxBaseClass device, NvxDeviceProperties props)
    {
        if (props.IsPrimaryAudioOnly())
        {
            DisableSecondaryAudio(device);
            return;
        }

        if (device.DmNaxRouting != null)
        {
            device.DmNaxRouting.DmNaxReceive.EnableAutomaticInitiation();
            device.DmNaxRouting.DmNaxTransmit.EnableAutomaticInitiation();

            //Receivers should be in manual mode all the time - auto mode is only if you want NaxAudio to follow the video route, which is not common
            device.DmNaxRouting.SecondaryAudioMode = DmNvxBaseClass.DmNvx35xSecondaryAudio.eSecondaryAudioMode.Manual;
            if (!string.IsNullOrEmpty(props.MulticastAudioAddress))
            {
                //This is only true if the rx is being used to transmit audio, in which case config MUST define the multicast address
                //There is no video multicast address on a receiver so no ability to deduct multicast audio address from the video address
                device.DmNaxRouting.DmNaxTransmit.MulticastAddress.StringValue = props.MulticastAudioAddress;
            }
        }
        if (device.SecondaryAudio != null)
        {
            device.SecondaryAudio.EnableAutomaticInitiation();

            //Receivers should be in manual mode all the time - auto mode is only if you want NaxAudio to follow the video route, which is not common
            device.SecondaryAudio.SecondaryAudioMode = DmNvxBaseClass.DmNvx35xSecondaryAudio.eSecondaryAudioMode.Manual;
            if (!string.IsNullOrEmpty(props.MulticastAudioAddress))
            {
                //This is only true if the rx is being used to transmit audio, in which case config MUST define the multicast address
                //There is no video multicast address on a receiver so no ability to deduct multicast audio address from the video address
                device.SecondaryAudio.MulticastAddress.StringValue = props.MulticastAudioAddress;
            }
        }
    }

    /// <summary>
    /// audioMode "primaryOnly": the device only uses the audio carried in its primary stream, so
    /// secondary audio (NAX) is turned off instead of being put in Manual/Automatic.
    /// </summary>
    private static void DisableSecondaryAudio(DmNvxBaseClass device)
    {
        Debug.LogInformation("audioMode is primaryOnly, disabling secondary audio (NAX)");

        if (device.DmNaxRouting != null)
        {
            // Automatic Start/Stop must be off or the device can still advertise an AES67 transmit stream
            // even with the mode Disabled (confirmed on a live system with a receiver)
            device.DmNaxRouting.DmNaxReceive.DisableAutomaticInitiation();
            device.DmNaxRouting.DmNaxTransmit.DisableAutomaticInitiation();
            device.DmNaxRouting.SecondaryAudioMode = DmNvxBaseClass.DmNvx35xSecondaryAudio.eSecondaryAudioMode.Disabled;
        }

        if (device.SecondaryAudio != null)
        {
            device.SecondaryAudio.DisableAutomaticInitiation();
            device.SecondaryAudio.SecondaryAudioMode = DmNvxBaseClass.DmNvx35xSecondaryAudio.eSecondaryAudioMode.Disabled;
        }
    }
}