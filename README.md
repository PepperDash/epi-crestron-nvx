# PepperDash NVX Plugin

The NVX plugin endeavors to provide device control and routing over Crestron NVX type devices without the need for an XIO director.

## Essentials Version

The NVX plugin current requires Essentials 2.7.4 or later.

> [!IMPORTANT]
> The name property in the Esssentials Device config is what the actual NVX device will be named.  This value must not contain any spaces or special characters.  

## Join Map

See details section below for detailed description of device properties.

### Joins

| Join | Digital                | Analog                   | Serial                   |
| ---- | ---------------------- | ------------------------ | ------------------------ |
| 1    | Device Online          | Video Route              | Video Route              |
| 2    | Stream Started         | Audio Route              | Audio Route              |
| 3    | HDMI01 Sync Detected   | Video Input              | Video Input              |
| 4    | HDMI02 Sync Detected   | Audio Input              | Audio Input              |
| 5    | -                      | USB Route                | USB Route                |
| 6    | Supports HDMI01        | HDMI01 HDCP Capability   | HDMI01 HDCP Capability   |
| 7    | Supports HDMI02        | HDMI02 HDCP Capability   | HDMI02 HDCP Capability   |
| 8    | Output Disabled by Hdcp| Hdmi Output Res.         | Hdmi Output Res.         |
| 9    | Supports Videowall     | Videowall Mode           | -                        |
| 10   | -                      | Video Aspect Ratio Mode  | Dante Input              |
| 11   | -                      | Nax Input                | Device Name              |
| 12   | Supports Nax           | Nax Route                | Nax Route                |
| 13   | -                      | Nax Input                | Nax Input                |
| 14   | -                      | -                        | Stream Url               |
| 15   | -                      | -                        | Multicast Video Address  |
| 16   | -                      | -                        | Secondary Audio Address  |
| 17   | -                      | -                        | NAX Tx Address           |
| 18   | -                      | -                        | NAX Rx Address           |

## Join Details

1. Video Source = In RX mode; will route the video stream of the device with the Virtual ID of the value selected to the receiver.  No action in TX mode.
2. Audio Source = In RX mode; will route the audio stream of the device with the Virtual ID of the value selected to the receiver.  No action in TX mode.
3. Video Input Source = Selects the video source of the TX/RX.  DISABLE = 0, Hdmi1 = 1, Hdmi2 = 2, Stream = 3.  This is set automatically in config; do not recommend changing.
4. Audio Input Source = Selected the audio source of the TX/RX.  AUTOMATIC = 0, NoAudioSelected = 0, Input1 = 1, Input2 = 2, Analog Audio = 3, PrimaryStreamAudio = 4, Secondary Stream Audio = 5, Dante = 6(Not yet supported).  This is set automatically in config; do not recommend changing.
5. Device Mode = Reports the device mode.  RX = 0, TX = 1
6. HDCP Capability = Reports and sets HDCP cabaility on selected input.  HDCPSupportOff = 0, HDCPSupportAuto = 1, HDCP1xSupport = 2, HDCP2xSupport = 3
7. HDCP Supported Level = UNUSED for NVX devices
8. HDMI Output Horizontal Resolution = Custom Wharton usage; reports the horizontal resolution of the connected display on the HDMI output.

## Config Example

```JSON
{
    "key": "Tx-1",
    "uid": 1,
    "name": "Laptop",
    "type": "DmNvx351",
    "group": "nvx",
    "properties": {
        "control": {
            "method": "ipid",
            "ipid": "41"
        },
        "mode": "tx",
        "deviceId": 1,
        "multicastVideoAddress": "239.0.0.2",
        "multicastAudioAddress": "239.0.0.3",
        "usb": {
            "mode": "local",
            "default": "nvx-decoder11",
            "followVideo": false
        }
    }
},
{
    "key": "Rx-1",
    "uid": 74,
    "name": "PC-Cam",
    "type": "DmNvx363",
    "group": "nvx",
    "properties": {
        "control": {
            "method": "ipid",
            "ipid": "51"
        },
        "mode": "rx",
        "deviceId": 1,
        "usb": {
            "mode": "remote",
            "default": "nvx-encoder5",
            "followVideo": false
        }
    }
}
```

### Config Details

__Properties:__

1. IPID = sets the IPID of the device.
2. Model = Case-insentive model number of the actual NVX device.
3. Mode = VALID VALUES: { "tx", "rx" }; sets the device as a transmitter or receiver.  This must be defined or else the application
will throw an exception.  Many default values are set based on this property.  Adjusting this value via the web interface is _not_ supported.
4. Device Id: A unique number that can be thought of as an "input" or "output" number when performing routing.  For example, if you required to route
TX-1 to RX-1, you would send a value of 1 to the Video Source input of RX-1.
5. Multicast Video Address = Sets the local multicast Video address that a transmitter will attempt to stream to.  This address __must__ have an even number as the last Octet and is recommended to fall within a locally scoped mulitcast address range. Recommended reading : [http://www.tcpipguide.com/free/t_IPMulticastAddressing.htm]
6. Multicast Audio Address = Sets the local multicast Audio address that a transmitter will attempt to stream the secondary audio to.  In most cases set this to be +1 of the Multicast Video address.
7. Disable Output On No Stream (`disableOutputOnNoStream`) = RX only, default `false`.  When `true`, clearing the receiver's stream (routing source 0 / None) also sets its video source to Disable, so the HDMI output drops sync instead of sending black.  Routing any stream switches the video source back to Stream.  Use it on receivers feeding a codec content input, where a black-but-synced signal would start or hold a content share.
8. Audio Mode = OPTIONAL. VALID VALUES: { "auto", "primaryOnly" }; default "auto".  With "primaryOnly" the device only uses the audio carried in its primary (video) stream and never selects the secondary audio (NAX/AES67) stream.  Audio can then only come from the same transmitter as the video:
    - Routes that would need secondary audio (audio from a different transmitter than the video) are ignored with a warning, and the audio is left unchanged.  If the audio is on the primary stream it follows the video.
    - Clearing the audio on a matrix route (routing `none` for audio) cannot silence the device without clearing its video, so the audio is left unchanged with a warning.
    - No secondary audio tie line is created for the device, so Essentials routing reaches its audio only through the primary stream.
    - The Audio Route join and Audio Input Source = 5 (Secondary Stream Audio) are ignored.
    - A `defaultAudioInput` of `DmNaxAudio` is ignored and logged as an error.
    - Secondary audio (NAX) is set to `Disabled` with Automatic Start/Stop turned off on the device, on both transmitters and receivers, so it neither sends nor receives a secondary audio stream.

```JSON
"properties": {
    "mode": "rx",
    "deviceId": 1,
    "audioMode": "primaryOnly"
}
```

## Feature Requests

## NVX Router

When using the `nvxRouter` the following `nvxRoutingPort` types are available.

```
stream
hdmi1
hdmi2
analogAudio
primaryAudio
secondaryAudio
danteAudio
dmNaxAudio
automatic
noSwitch
```

### NVX Router Config Example

```json
{
    "key": "nvx-router",
    "name": "NvxRouter",
    "type": "dynNvx",
    "group": "nvx",
    "properties": {
        "transmitters": {
            "1"  : { "deviceKey": "nvxTx1" , "videoName": "Input 1" , "nvxRoutingPort": "hdmi1" },
            "2"  : { "deviceKey": "nvxTx2" , "videoName": "Input 2" , "nvxRoutingPort": "hdmi1" },
            "3"  : { "deviceKey": "nvxTx3" , "videoName": "Input 3" , "nvxRoutingPort": "hdmi1" },
            "4"  : { "deviceKey": "nvxTx4" , "videoName": "Input 4" , "nvxRoutingPort": "hdmi1" }
        },
        "receivers": {
            "1"  : { "deviceKey": "nvxRx1" , "videoName": "Output 1"      },
            "2"  : { "deviceKey": "nvxRx2" , "videoName": "Output 2"      },
            "3"  : { "deviceKey": "nvxRx3" , "videoName": "Output 3"      },
            "4"  : { "deviceKey": "nvxRx4" , "videoName": "Output 4"      }
        },
        "audioTransmitters": {
            "1" : { "deviceKey": "nvxTx1" , "audioName": "Input 1" , "nvxRoutingPort": "hdmi1"       },
            "2" : { "deviceKey": "nvxTx2" , "audioName": "Input 2" , "nvxRoutingPort": "hdmi1"       },
            "3" : { "deviceKey": "nvxTx3" , "audioName": "Input 3" , "nvxRoutingPort": "hdmi1"       },
            "4" : { "deviceKey": "nvxTx4" , "audioName": "Input 4" , "nvxRoutingPort": "analogAudio" }
        },
        "audioReceivers": {
            "1"  : { "deviceKey": "nvxTx1" , "audioName": "Output 1"  },
            "2"  : { "deviceKey": "nvxTx2" , "audioName": "Output 2"  },
            "3"  : { "deviceKey": "nvxTx3" , "audioName": "Output 3"  },
            "4"  : { "deviceKey": "nvxTx4" , "audioName": "Output 4"  }
        }
    }
}
```

## USB Routing

- Local = `PC`
- Remote = `Keyboard/Mouse`

### NVX Plugin Device ID Offsets (when bridged)

- Encoder-to-Decoder: `0 + deviceId`
- Decoder-to-Decoder: `1000 + deviceId`

### NVX TX USB Configuration Object

```json
"usb": { "mode": "{local OR remote}", "followVideo": false, "isLayer3": false}
```

### NVX RX USB Configuration Object

```json
"usb": { "mode": "{local OR remote}", "followVideo": false, "isLayer3": false }
```
<!-- START Minimum Essentials Framework Versions -->

<!-- END Minimum Essentials Framework Versions -->
<!-- START Config Example -->
### Config Example

```json
{
    "key": "GeneratedKey",
    "uid": 1,
    "name": "GeneratedName",
    "type": "amplifier",
    "group": "Group",
    "properties": {
        "transmitters": {
            "SampleString": {
                "DeviceKey": "SampleString",
                "VideoName": "SampleString",
                "NvxRoutingPort": "SampleString"
            }
        },
        "receivers": {
            "SampleString": {
                "DeviceKey": "SampleString",
                "VideoName": "SampleString",
                "NvxRoutingPort": "SampleString"
            }
        },
        "audioTransmitters": {
            "SampleString": {
                "DeviceKey": "SampleString",
                "AudioName": "SampleString",
                "NvxRoutingPort": "SampleString"
            }
        },
        "audioReceivers": {
            "SampleString": {
                "DeviceKey": "SampleString",
                "AudioName": "SampleString",
                "NvxRoutingPort": "SampleString"
            }
        }
    }
}
```
<!-- END Config Example -->
<!-- START Supported Types -->
### Supported Types

- amplifier
<!-- END Supported Types -->
<!-- START Join Maps -->

<!-- END Join Maps -->
<!-- START Interfaces Implemented -->
### Interfaces Implemented

- INvxApplicationBuilder
- IRoutingInputs
- IOnline
- IRoutingMidpointWithFeedback
- INvxOutputSlot
- IHasNamedRoutingSlots
- INvxInputSlot
- IUsbcInput
- IHdmiOutput
- IVideowallMode
- IHdmiInput
- IUsbStreamWithHardware
- IStreamWithHardware
- ICurrentStream
- ICurrentSecondaryAudioStream
- ISecondaryAudioStreamWithHardware
- IBasicVolumeWithFeedback
- ICurrentVideoInput
- ICurrentNaxInput
- ICurrentAudioInput
- ICurrentDanteInput
- INvxE3XDeviceWithHardware
- IComPorts
- IIROutputPorts
- INvxDirector
- ICommunicationMonitor
- ICec
- INvx35XDeviceWithHardware
- INvxD3XDeviceWithHardware
- IMultiview
- IMockStreamReceiver
- ISecondaryAudioStream
- IBridgeAdvanced
- IHasFeedback
- INvxE20DeviceWithHardware
- IPrimaryAudioOnly
- IDeviceInfoProvider
- INvxNetworkPortInformation
- IDisableOutputOnNoStream
- IQueueMessage
- IKeyed
- IHandleInputSwitch
<!-- END Interfaces Implemented -->
<!-- START Base Classes -->
### Base Classes

- MessengerBase
- EssentialsBridgeableDevice
- EssentialsDevice
- JoinMapBaseAdvanced
- UsbcInputBase
- HdmiOutput
- HdmiInputBase
- VideoStream
- SecondaryAudioStream
- BaseStreamingDeviceProperties
- StatusMonitorBase
- NvxBaseDevice
- ReconfigurableDevice
- Enumeration<AudioOutputEnum>
- Enumeration<NaxInputEnum>
- Enumeration<VideoInputEnum>
- Enumeration<StreamingStatusEnum>
- Enumeration<AudioInputEnum>
- Enumeration<DeviceInputEnum>
- Enumeration<VideoOutputEnum>
- Enumeration<HdcpCapabilityEnum>
- Enumeration<DeviceModeEnum>
- NvxBaseDeviceFactory<Nvx38X>
- NvxBaseDeviceFactory<Nvx35X>
- NvxBaseDeviceFactory<NvxE20>
- NvxBaseDeviceFactory<NvxMockDevice>
- NvxBaseDeviceFactory<NvxD3X>
- NvxBaseDeviceFactory<NvxE3X>
- NvxBaseDeviceFactory<Nvx36X>
<!-- END Base Classes -->
<!-- START Public Methods -->
### Public Methods

- public void Secondary_Input_Port_Does_Not_Register_VideoStatus_Feedbacks(string portClassName)
- public void Config_Class_Exists(string className)
- public void Config_Has_Parameterless_Constructor(string className)
- public void Config_Has_Expected_Property(string className, string propertyName)
- public void Assembly_Loads_Successfully()
- public void Assembly_Name_Matches_Expected()
- public void Factory_Count_Matches_Expected()
- public void Factory_Exists_ByName(string factoryClassName)
- public void All_Factories_Have_Parameterless_Constructor()
- public void Factory_Source_Sets_MinimumEssentialsFrameworkVersion_Via_Shared_Const(string factoryClassName)
- public void NvxDirectorFactory_Sets_MinimumEssentialsFrameworkVersion_Via_Shared_Const()
- public void SharedMinimumEssentialsVersionConst_Matches_Expected()
- public void Factory_Source_Contains_TypeName(string factoryClassName, string typeName)
- public void BaseFactory_Source_Has_Active_Case_For_TypeName(string typeName)
- public void SendUpdate()
- public EssentialsDevice Build()
- public void SetAudioFollowsVideoTrue()
- public void SetAudioFollowsVideoFalse()
- public void SetHdcpState(ushort state)
- public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
- public void ExecuteSwitch(
        object inputSelector,
        object outputSelector,
        eRoutingSignalType signalType
    )
- public void TestUsbRoute(string inputPortKey, string outputPortKey)
- public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
- public void ExecuteSwitch(
        object inputSelector,
        object outputSelector,
        eRoutingSignalType signalType
    )
- public void ExecuteSwitch(
        object inputSelector,
        object outputSelector,
        eRoutingSignalType signalType
    )
- public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
- public void ExecuteNumericSwitch(ushort input, ushort output, eRoutingSignalType type)
- public void Route(string inputSlotKey, string outputSlotKey, eRoutingSignalType type)
- public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
- public void ExecuteSwitch(
        object inputSelector,
        object outputSelector,
        eRoutingSignalType signalType
    )
- public void MakeUsbRoute(IUsbStreamWithHardware hardware)
- public void ClearCurrentUsbRoute()
- public void ClearRemoteUsbRoute()
- public void WatchTransmitters()
- public void UpdateCurrentRoute()
- public void WatchTransmitters()
- public void VolumeUp(bool pressRelease)
- public void VolumeDown(bool pressRelease)
- public void MuteToggle()
- public void SetVolume(ushort level)
- public void MuteOn()
- public void MuteOff()
- public void VolumeUp(bool pressRelease)
- public void VolumeDown(bool pressRelease)
- public void MuteToggle()
- public void SetVolume(ushort level)
- public void MuteOn()
- public void MuteOff()
- public void VolumeUp(bool pressRelease)
- public void VolumeDown(bool pressRelease)
- public void MuteToggle()
- public void SetVolume(ushort level)
- public void MuteOn()
- public void MuteOff()
- public void VolumeUp(bool pressRelease)
- public void VolumeDown(bool pressRelease)
- public void MuteToggle()
- public void SetVolume(ushort level)
- public void MuteOn()
- public void MuteOff()
- public void CheckIfDeviceIsOnlineAndUpdate()
- public void ExecuteSwitch(object inputSelector, object outputSelector, eRoutingSignalType signalType)
- public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
- public void ClearCurrentUsbRoute()
- public void MakeUsbRoute(IUsbStreamWithHardware hardware)
- public void ExecuteSwitch(object inputSelector, object outputSelector, eRoutingSignalType signalType)
- public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
- public void ExecuteSwitch(object inputSelector, object outputSelector, eRoutingSignalType signalType)
- public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
- public void VolumeUp(bool pressRelease)
- public void VolumeDown(bool pressRelease)
- public void MuteToggle()
- public void SetVolume(ushort level)
- public void MuteOn()
- public void MuteOff()
- public void ClearCurrentUsbRoute()
- public void MakeUsbRoute(IUsbStreamWithHardware hardware)
- public void ExecuteSwitch(
        object inputSelector,
        object outputSelector,
        eRoutingSignalType signalType
    )
- public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
- public void VolumeUp(bool pressRelease)
- public void VolumeDown(bool pressRelease)
- public void MuteToggle()
- public void SetVolume(ushort level)
- public void MuteOn()
- public void MuteOff()
- public void ClearCurrentUsbRoute()
- public void MakeUsbRoute(IUsbStreamWithHardware hardware)
- public void ExecuteSwitch(
        object inputSelector,
        object outputSelector,
        eRoutingSignalType signalType
    )
- public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
- public void VolumeUp(bool pressRelease)
- public void VolumeDown(bool pressRelease)
- public void MuteToggle()
- public void SetVolume(ushort level)
- public void MuteOn()
- public void MuteOff()
- public void ExecuteSwitch(
        object inputSelector,
        object outputSelector,
        eRoutingSignalType signalType
    )
- public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
- public void ReceiveStream(IStream tx)
- public void ExecuteNumericSwitch(ushort input, ushort output, eRoutingSignalType type)
- public void SetCommStatus(string status)
- public void SetOnline(bool online)
- public void SetStatus(MonitorStatus status)
- public void SetSyncState(bool state)
- public void SetIsOnline(bool state)
- public void LinkToApi(
        BasicTriList trilist,
        uint joinStart,
        string joinMapKey,
        EiscApiAdvanced bridge
    )
- public void ExecuteSwitch(object inputSelector, object outputSelector, eRoutingSignalType signalType)
- public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
- public void UpdateDeviceInfo()
- public void LinkToApi(BasicTriList trilist, uint joinStart, string joinMapKey, EiscApiAdvanced bridge)
- public void Dispatch()
- public void HandleSwitch(object input, eRoutingSignalType type)
- public void HandleSwitch(object input, eRoutingSignalType type)
- public void HandleSwitch(object input, eRoutingSignalType type)
- public void HandleSwitch(object input, eRoutingSignalType type)
- public int CompareTo(Enumeration<TEnum> other)
- public int CompareTo(object other)
<!-- END Public Methods -->
<!-- START Bool Feedbacks -->
### Bool Feedbacks

- HdmiSyncDetected
- IsOnline
- DisabledByHdcp
- IsOnline
- IsOnline
- IsOnline
- IsOnline
- IsOnline
- IsOnline
- IsOnline
- EnabledFeedback
- DisabledByHdcp
- IsOnline
- EnabledFeedback
- IsOnline
- EnabledFeedback
- IsOnline
- EnabledFeedback
- IsOnline
- IsStreamingVideo
- EnabledFeedback
- IsOnline
- IsStreamingSecondaryAudio
- EnabledFeedback
- MuteFeedback
- MuteFeedback
- MuteFeedback
- MuteFeedback
- AutomaticInputRoutingEnabled
- IsOnline
- EnabledFeedback
- IsOnline
- EnabledFeedback
- IsOnline
- EnabledFeedback
- IsOnline
- EnabledFeedback
- IsOnline
- DisabledByHdcp
- DisabledByHdcp
- MuteFeedback
- DisabledByHdcp
- MuteFeedback
- DisabledByHdcp
- MultiviewEnabled
- MuteFeedback
- IsOnline
- IsStreamingVideo
- IsStreamingSecondaryAudio
- SyncDetected
- EnabledFeedback
- IsStreamingVideo
- IsStreamingSecondaryAudio
- IsOnline
- EnabledFeedback
<!-- END Bool Feedbacks -->
<!-- START Int Feedbacks -->
### Int Feedbacks

- CurrentAudioRouteId
- HdcpState
- HdcpCapability
- CurrentVideoRouteId
- HorizontalResolution
- AspectRatioMode
- DeviceMode
- HorizontalResolution
- DeviceMode
- VideowallMode
- VideoAspectRatioMode
- DeviceMode
- DeviceMode
- DeviceMode
- CurrentStreamId
- CurrentSecondaryAudioStreamId
- DeviceMode
- VolumeLevelFeedback
- VolumeLevelFeedback
- VolumeLevelFeedback
- VolumeLevelFeedback
- CurrentVideoInputValue
- DeviceMode
- CurrentNaxInputValue
- DeviceMode
- CurrentAudioInputValue
- DeviceMode
- DeviceMode
- CurrentDanteInputValue
- HorizontalResolution
- VideoAspectRatioMode
- VideowallMode
- HorizontalResolution
- VolumeLevelFeedback
- HorizontalResolution
- VideoAspectRatioMode
- VideowallMode
- VolumeLevelFeedback
- HorizontalResolution
- VideoAspectRatioMode
- VideowallMode
- MultiviewLayout
- VolumeLevelFeedback
- DeviceMode
- CurrentVideoRouteValue
- CurrentAudioInputValue
- CurrentNaxInputValue
- CurrentVideoInputValue
- DeviceMode
- CurrentStreamId
- CurrentSecondaryAudioStreamId
<!-- END Int Feedbacks -->
<!-- START String Feedbacks -->
### String Feedbacks

- AudioName
- CurrentAudioRouteName
- InputResolution
- NameFeedback
- VideoName
- AudioName
- NameFeedback
- VideoName
- CurrentVideoRouteName
- EdidManufacturer
- EdidManufacturer
- OutputResolution
- UsbLocalId
- VideoStreamStatus
- StreamUrl
- MulticastAddress
- CurrentStreamName
- CurrentSecondaryAudioStreamName
- SecondaryAudioStreamStatus
- SecondaryAudioAddress
- TxAudioAddress
- RxAudioAddress
- CurrentVideoInput
- CurrentNaxInput
- CurrentAudioInput
- CurrentDanteInput
- EdidManufacturer
- OutputResolution
- UsbLocalId
- EdidManufacturer
- OutputResolution
- EdidManufacturer
- OutputResolution
- UsbLocalId
- EdidManufacturer
- OutputResolution
- WindowAStreamUrl
- WindowBStreamUrl
- WindowCStreamUrl
- WindowDStreamUrl
- WindowEStreamUrl
- WindowFStreamUrl
- UsbLocalId
- StreamUrl
- SecondaryAudioAddress
- TxAudioAddress
- RxAudioAddress
- VideoStreamStatus
- SecondaryAudioStreamStatus
- MulticastAddress
- CurrentVideoRouteName
- CurrentAudioInput
- CurrentNaxInput
- CurrentVideoInput
- StreamUrl
- VideoStreamStatus
- CurrentStreamName
- SecondaryAudioAddress
- TxAudioAddress
- RxAudioAddress
- SecondaryAudioStreamStatus
- CurrentSecondaryAudioStreamName
- MulticastAddress
<!-- END String Feedbacks -->
