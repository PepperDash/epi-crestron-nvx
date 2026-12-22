using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Timers;
using Crestron.SimplSharp;
using Crestron.SimplSharpPro;
using Crestron.SimplSharpPro.DM.Streaming;
using NvxEpi.Abstractions.HdmiInput;
using NvxEpi.Abstractions.HdmiOutput;
using NvxEpi.Abstractions.InputSwitching;
using NvxEpi.Abstractions.SecondaryAudio;
using NvxEpi.Abstractions.Stream;
using NvxEpi.Extensions;
using NvxEpi.Features.Config;
using NvxEpi.Features.InputSwitching;
using NvxEpi.Features.Monitor;
using NvxEpi.Features.Streams.Audio;
using NvxEpi.Features.Streams.Video;
using NvxEpi.McMessengers;
using NvxEpi.Services.Feedback;
using NvxEpi.Services.InputPorts;
using NvxEpi.Services.Messages;
using NvxEpi.Services.Utilities;
using PepperDash.Core;
using PepperDash.Core.Logging;
using PepperDash.Essentials.Core;
using PepperDash.Essentials.Core.Config;
using PepperDash.Essentials.Core.DeviceInfo;
using PepperDash.Essentials.Core.DeviceTypeInterfaces;
using PepperDash.Essentials.Core.Queues;

namespace NvxEpi.Devices;

public abstract class NvxBaseDevice
    : EssentialsBridgeableDevice,
        ICurrentVideoInput,
        ICurrentAudioInput,
        ICurrentStream,
        ICurrentSecondaryAudioStream,
        IPrimaryAudioOnly,
        ICurrentNaxInput,
        ICommunicationMonitor,
        IDeviceInfoProvider,
        INvxNetworkPortInformation,
        IDisableOutputOnNoStream
{
    private ICurrentSecondaryAudioStream _currentSecondaryAudioStream;
    private ICurrentStream _currentVideoStream;
    private ICurrentVideoInput _videoSwitcher;
    private ICurrentAudioInput _audioSwitcher;
    private ICurrentNaxInput _naxSwitcher;
    private readonly NvxEnableMatchingProperties matchingProperties;
    private readonly NvxDeviceProperties deviceProperties;

    private readonly RoutingPortCollection<RoutingInputPort> _inputPorts = new();

    private readonly RoutingPortCollection<RoutingOutputPort> _outputPorts = new();

    private string _hardwareName;
    private const string _showNvxCmd = "shownvxinfo";
    private const string _showNvxCmdHelp = "Prints all keyed feedback status";

    public readonly string DefaultMulticastRoute;

    public bool DisableOutputOnNoStream { get; }

    private static IQueue<IQueueMessage> _queue;

    private System.Timers.Timer debounceTimer;

    static NvxBaseDevice()
    {
        CrestronConsole.AddNewConsoleCommand(
            s => DeviceConsole.PrintInfoForAllDevices(),
            _showNvxCmd,
            _showNvxCmdHelp,
            ConsoleAccessLevelEnum.AccessAdministrator
        );
    }

    protected NvxBaseDevice(
        DeviceConfig config,
        Func<DmNvxBaseClass> getHardware,
        bool isTransmitter
    )
        : base(config.Key, config.Name)
    {
        if (getHardware == null)
            throw new ArgumentNullException(nameof(getHardware));

        _queue ??= new GenericQueue(
            "NvxDeviceBuildQueue",
            ThreadPriority.Lowest,
            200
        );

        Feedbacks = new FeedbackCollection<Feedback>();
        var props = NvxDeviceProperties.FromDeviceConfig(config);
        deviceProperties = props;
        matchingProperties = props.EnableMatching;

        if (!props.IsValidAudioMode())
        {
            this.LogWarning(
                "Invalid audioMode '{audioMode}'. Valid values are 'auto' or 'primaryOnly'. Using 'auto'",
                props.AudioMode
            );
        }
        EnabledFeedback = new BoolFeedback(Key + "-isEnabled", () => isEnabled);

        EnabledFeedback.OutputChange += (sender, args) =>
        {
            this.LogInformation("EnabledFeedback changed to {newValue}", args.BoolValue);
        };

        isEnabled = true;
        EnabledFeedback.FireUpdate();

        if (matchingProperties != null)
        {
            PortInformationChanged += (sender, args) =>
            {
                if (!string.IsNullOrEmpty(matchingProperties.DefaultGateway))
                {
                    isEnabled = string.Equals(
                        Hardware.Network.DefaultRouterFeedback.StringValue,
                        matchingProperties.DefaultGateway,
                        StringComparison.OrdinalIgnoreCase);
                }

                this.LogInformation("EnableMatching: Device {key} isEnabled set to {isEnabled} based on DefaultGateway {defaultGateway}", Key, isEnabled, matchingProperties.DefaultGateway);
                EnabledFeedback.FireUpdate();
            };
        }

        DeviceId = props.DeviceId;
        IsTransmitter = isTransmitter;

        AutomaticInput.AddRoutingPort(this);
        NoSwitchInput.AddRoutingPort(this);

        DefaultMulticastRoute = props.DefaultMulticastSource;
        DisableOutputOnNoStream = props.DisableOutputOnNoStream;

        SetDeviceName();

        AddPreActivationAction(() => Hardware = getHardware());
        AddPreActivationAction(() =>
            CommunicationMonitor = new NvxCommunicationMonitor(this, 10000, 30000, Hardware)
        );
        AddPreActivationAction(() => RegisterForOnlineFeedback(Hardware));
        AddPostActivationAction(() => RegisterForNetworkChangeFeedback());
        AddPostActivationAction(() =>
        {
            (_currentVideoStream as CurrentVideoStream)?.WatchTransmitters();
            (_currentSecondaryAudioStream as CurrentSecondaryAudioStream)?.WatchTransmitters();
        });

        debounceTimer = new System.Timers.Timer(30000) { Enabled = false, AutoReset = false };

        debounceTimer.Elapsed += (sender, args) =>
        {
            this.LogDebug("Network change detected, updating network port information");

            debounceTimer.Enabled = false;

            foreach (var port in NetworkPorts)
            {
                this.LogVerbose(
                    "Port {portNumber} port name: {portName} portDescription: {portDescription}\r\nvlanName: {vlanName} systemName: {systemName} systemDescription: {systemDescription} managementAddress: {managementAddress}",
                    port.DevicePortIndex,
                    port.PortName,
                    port.PortDescription,
                    port.VlanName,
                    port.SystemName,
                    port.SystemNameDescription,
                    port.IpManagementAddress
                );
            }

            PortInformationChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    private void RegisterForNetworkChangeFeedback()
    {
        if (Hardware == null)
        {
            this.LogError(
                "Cannot subscribe to network changes for {key}: Hardware is null",
                Key
            );
            return;
        }

        Hardware.Network.NetworkChange += (sender, args) =>
        {
            debounceTimer.Stop();
            debounceTimer.Start();
        };
    }

    private void SetDeviceName()
    {
        var tempName = string.IsNullOrEmpty(Name) ? Key : Name;
        tempName = tempName.Replace(' ', '-');
        var r = new Regex("[^a-zA-Z0-9-]"); //Replace all except alphanumeric and dash
        _hardwareName = r.Replace(tempName, "");
    }

    protected override bool CustomActivate()
    {
        try
        {
            Debug.LogMessage(Serilog.Events.LogEventLevel.Debug, "Activating...", this);

            if (matchingProperties == null)
            {
                this.LogInformation("EnableMatching: No matching properties set, device {key} is enabled by default", Key);
                isEnabled = true;
            }
            else
            {
                IsOnline.OutputChange += (sender, args) =>
                {
                    if (!args.BoolValue)
                    {
                        return;
                    }

                    if (!string.IsNullOrEmpty(matchingProperties.DefaultGateway))
                    {
                        isEnabled = string.Equals(
                            Hardware.Network.DefaultRouterFeedback.StringValue,
                            matchingProperties.DefaultGateway,
                            StringComparison.OrdinalIgnoreCase);
                    }

                    this.LogInformation("EnableMatching: Device {key} isEnabled set to {isEnabled} based on DefaultGateway {defaultGateway}", Key, isEnabled, matchingProperties.DefaultGateway);
                    EnabledFeedback.FireUpdate();
                };
            }

            DeviceMode = DeviceModeFeedback.GetFeedback(Hardware);

            Feedbacks.AddRange(
                new Feedback[]
                {
                    IsOnline,
                    EnabledFeedback,
                    new IntFeedback("DeviceId", () => DeviceId),
                    DeviceNameFeedback.GetFeedback(Name),
                    DeviceIpFeedback.GetFeedback(Hardware),
                    DeviceHostnameFeedback.GetFeedback(Hardware),
                    DeviceModeNameFeedback.GetFeedback(Hardware),
                    DanteInputFeedback.GetFeedback(Hardware),
                    DanteInputValueFeedback.GetFeedback(Hardware),
                    DeviceMode
                }
            );

            _currentVideoStream = new CurrentVideoStream(this);
            _currentSecondaryAudioStream = new CurrentSecondaryAudioStream(this);
            _videoSwitcher = new VideoInputSwitcher(this);
            _audioSwitcher = new AudioInputSwitcher(this);
            _naxSwitcher = new NaxInputSwitcher(this);

            RegisterForFeedback();
            CommunicationMonitor.Start();
            Hardware.Network.NetworkChange += (sender, args) => UpdateDeviceInfo();

            // Devices parented to the processor have no registration ordering dependency, so
            // register here — the same phase as v3.13.x. Devices behind an XIO Director must wait
            // for the director to register, which happens in NvxXioDirector.Initialize(), so those
            // stay on the Initialize() path below. Registration is idempotent (see
            // BuildNvxDeviceMessage.Dispatch), so enqueueing in both phases is safe.
            if (!HasXioDirectorParent)
                EnqueueHardwareRegistration();

            if (IsTransmitter || Hardware == null)
                return base.CustomActivate();
            if (Hardware.Control.ServerUrlFeedback.StringValue != string.Empty)
                Hardware.Control.ServerUrl.StringValue = string.Empty;
            if (string.IsNullOrEmpty(DefaultMulticastRoute))
            {
                Hardware.Control.ServerUrl.StringValue = DefaultMulticastRoute;
                this.DisableVideoOutputIfConfigured();
            }
            else if (DisableOutputOnNoStream)
            {
                // An earlier clear may have left the output on Disable; route the default like any other
                // stream so VideoSource goes back to Stream.
                this.SetStreamUrl(DefaultMulticastRoute);
            }
            else
            {
                Hardware.Control.ServerUrl.StringValue = DefaultMulticastRoute;
            }

            return base.CustomActivate();
        }
        catch (Exception ex)
        {
            Debug.LogMessage(ex, "Exception in base custom activate", this);
            return false;
        }
    }

    protected override void Initialize()
    {
        EnqueueHardwareRegistration();

        // If the hardware was already online by the time we got here, the OnlineStatusChange edge
        // that normally applies the config defaults has already passed, and properties such as
        // multicastVideoAddress would never be written. Apply them explicitly in that case.
        if (Hardware != null && Hardware.IsOnline)
        {
            this.LogDebug("Hardware already online at Initialize; applying config defaults directly");
            ApplyHardwareDefaults();
        }
    }

    private bool HasXioDirectorParent =>
        !string.IsNullOrEmpty(deviceProperties.ParentDeviceKey)
        && !deviceProperties.ParentDeviceKey.Equals("processor", StringComparison.OrdinalIgnoreCase);

    private void EnqueueHardwareRegistration()
    {
        if (Hardware == null)
        {
            this.LogError(
                "Cannot register hardware for {key}: Hardware is null. Config defaults "
                    + "(multicast addresses, default inputs, device name) will not be applied",
                Key
            );
            return;
        }

        if (Hardware.Registered)
            return;

        this.LogDebug("Enqueueing hardware registration for {key}", Key);
        _queue.Enqueue(new BuildNvxDeviceMessage(Key, Hardware));
    }

    /// <summary>
    /// Writes the config-supplied defaults (multicast video/audio addresses, default video/audio
    /// inputs, automatic initiation) to the hardware. Safe to call more than once.
    /// </summary>
    private void ApplyHardwareDefaults()
    {
        if (Hardware == null)
            return;

        try
        {
            Hardware.Control.Name.StringValue = _hardwareName;

            if (IsTransmitter || Hardware is DmNvxE10E20Base || Hardware is DmNvxE30)
                Hardware.SetTxDefaults(deviceProperties);
            else
            {
                Hardware.SetRxDefaults(deviceProperties);
                this.ReapplyDisableOutputIfNoStream();
            }
        }
        catch (Exception ex)
        {
            this.LogError(ex, "Failed to apply config defaults to hardware for {key}", Key);
        }
    }

    protected void AddMcMessengers()
    {
        var mc = DeviceManager.AllDevices.OfType<IMobileControl>().FirstOrDefault();

        if (mc == null)
        {
            Debug.LogMessage(
                Serilog.Events.LogEventLevel.Information,
                "Mobile Control not found",
                this
            );
            return;
        }

        var streamMessenger = new PrimaryStreamStatusMessenger(
            $"{Key}-streamStatus",
            $"/device/{Key}",
            this
        );

        mc.AddDeviceMessenger(streamMessenger);

        var secondaryAudioMessenger = new SecondaryAudioStatusMessenger(
            $"{Key}-secondaryAudioStreamStatus",
            $"/device/{Key}",
            this
        );

        mc.AddDeviceMessenger(secondaryAudioMessenger);

        var infoMessenger = new EndpointInfoMessenger(
            $"{Key}-endpointInfo",
            $"/device/{Key}",
            this
        );

        mc.AddDeviceMessenger(infoMessenger);

        if (this is not IHdmiInput hdmiInputDevice)
        {
            Debug.LogMessage(
                Serilog.Events.LogEventLevel.Information,
                "{key:l} does NOT implement IHdmiInput interface",
                this,
                Key
            );
            return;
        }

        Debug.LogMessage(
            Serilog.Events.LogEventLevel.Debug,
            "Generating HDMI Input messenger for {key:l}",
            this,
            Key
        );

        var hdmiInputMessenger = new IHdmiInputMessenger(
            $"{Key}-hdmiInputMessenger",
            $"/device/{Key}",
            hdmiInputDevice
        );

        mc.AddDeviceMessenger(hdmiInputMessenger);

        if (this is not IHdmiOutput hdmiOutputDevice)
        {
            Debug.LogMessage(
                Serilog.Events.LogEventLevel.Information,
                "{key:l} does NOT implement IHdmiOutput interface",
                this,
                Key
            );
            return;
        }

        var hdmiOutputMessenger = new IHdmiOutputMessenger(
            $"{Key}-hdmiOutputMessenger",
            $"/device/{Key}",
            hdmiOutputDevice
        );

        mc.AddDeviceMessenger(hdmiOutputMessenger);
    }

    public StringFeedback CurrentAudioInput
    {
        get { return _audioSwitcher.CurrentAudioInput; }
    }

    public StringFeedback CurrentNaxInput
    {
        get { return _naxSwitcher.CurrentNaxInput; }
    }

    public IntFeedback CurrentAudioInputValue
    {
        get { return _audioSwitcher.CurrentAudioInputValue; }
    }

    public IntFeedback CurrentNaxInputValue
    {
        get { return _naxSwitcher.CurrentNaxInputValue; }
    }

    public StringFeedback CurrentVideoInput
    {
        get { return _videoSwitcher.CurrentVideoInput; }
    }

    public IntFeedback CurrentVideoInputValue
    {
        get { return _videoSwitcher.CurrentVideoInputValue; }
    }

    public int DeviceId { get; private set; }

    public IntFeedback DeviceMode { get; private set; }

    public DmNvxBaseClass Hardware { get; private set; }

    public RoutingPortCollection<RoutingInputPort> InputPorts
    {
        get { return _inputPorts; }
    }

    public bool IsTransmitter { get; private set; }

    /// <summary>
    /// True when config sets "audioMode": "primaryOnly"; the device never selects the
    /// secondary audio (NAX/AES67) stream
    /// </summary>
    public bool PrimaryAudioOnly
    {
        get { return deviceProperties.IsPrimaryAudioOnly(); }
    }

    public RoutingPortCollection<RoutingOutputPort> OutputPorts
    {
        get { return _outputPorts; }
    }

    public override string ToString()
    {
        return Key;
    }

    private void RegisterForOnlineFeedback(GenericBase hardware)
    {
        if (hardware == null)
        {
            this.LogError(
                "Cannot subscribe to online status for {key}: Hardware is null. Config defaults "
                    + "(multicast addresses, default inputs, device name) will not be applied",
                Key
            );
            return;
        }

        hardware.OnlineStatusChange += (device, args) =>
        {
            // Apply the config defaults before fanning out feedback updates. A feedback whose
            // evaluator throws (e.g. a null sig on hardware that isn't fully up) must not be able
            // to prevent multicast addresses and default inputs from being written.
            if (args.DeviceOnLine)
                ApplyHardwareDefaults();

            try
            {
                Feedbacks.Where(x => x != null).ToList().ForEach(f => f.FireUpdate());
            }
            catch (Exception ex)
            {
                this.LogError(ex, "Error firing feedback updates on online change for {key}", Key);
            }
        };
    }

    private void RegisterForFeedback()
    {
        DeviceDebug.RegisterForDeviceFeedback(this);
        DeviceDebug.RegisterForPluginFeedback(this);
    }

    public StringFeedback StreamUrl
    {
        get { return _currentVideoStream.StreamUrl; }
    }

    public BoolFeedback IsStreamingVideo
    {
        get { return _currentVideoStream.IsStreamingVideo; }
    }

    public StringFeedback VideoStreamStatus
    {
        get { return _currentVideoStream.VideoStreamStatus; }
    }

    public StringFeedback CurrentStreamName
    {
        get { return _currentVideoStream.CurrentStreamName; }
    }

    public IntFeedback CurrentStreamId
    {
        get { return _currentVideoStream.CurrentStreamId; }
    }

    public StringFeedback SecondaryAudioAddress
    {
        get { return _currentSecondaryAudioStream.SecondaryAudioAddress; }
    }

    public StringFeedback TxAudioAddress
    {
        get { return _currentSecondaryAudioStream.TxAudioAddress; }
    }

    public StringFeedback RxAudioAddress
    {
        get { return _currentSecondaryAudioStream.RxAudioAddress; }
    }

    public BoolFeedback IsStreamingSecondaryAudio
    {
        get { return _currentSecondaryAudioStream.IsStreamingSecondaryAudio; }
    }

    public StringFeedback SecondaryAudioStreamStatus
    {
        get { return _currentSecondaryAudioStream.SecondaryAudioStreamStatus; }
    }

    public StringFeedback CurrentSecondaryAudioStreamName
    {
        get { return _currentSecondaryAudioStream.CurrentSecondaryAudioStreamName; }
    }

    public IntFeedback CurrentSecondaryAudioStreamId
    {
        get { return _currentSecondaryAudioStream.CurrentSecondaryAudioStreamId; }
    }

    public StringFeedback MulticastAddress
    {
        get { return _currentVideoStream.MulticastAddress; }
    }

    public FeedbackCollection<Feedback> Feedbacks { get; private set; }

    public BoolFeedback IsOnline
    {
        get { return CommunicationMonitor.IsOnlineFeedback; }
    }

    public StatusMonitorBase CommunicationMonitor { get; private set; }

    public void UpdateDeviceInfo()
    {
        DeviceInfo = new DeviceInfo
        {
            IpAddress = Hardware.Network.IpAddressFeedback.StringValue,
            HostName = Hardware.Network.HostNameFeedback.StringValue,
            MacAddress = string.Empty,
            FirmwareVersion = string.Empty,
        };

        var handler = DeviceInfoChanged;
        if (handler == null)
            return;

        handler(this, new DeviceInfoEventArgs { DeviceInfo = DeviceInfo });
    }

    public DeviceInfo DeviceInfo { get; private set; }

    public List<NvxNetworkPortInformation> NetworkPorts =>
        Hardware
            .Network.LldpPort.Values.Select(port => new NvxNetworkPortInformation(
                port,
                port.Number
            ))
            .ToList();

    private bool isEnabled;
    public bool IsEnabled => isEnabled;

    public BoolFeedback EnabledFeedback { get; }

    public event DeviceInfoChangeHandler DeviceInfoChanged;

    public event EventHandler PortInformationChanged;
}
