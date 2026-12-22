using System;
using System.Collections.Generic;
using System.Linq;
using Crestron.SimplSharp;
using Crestron.SimplSharpPro;
using Crestron.SimplSharpPro.DM;
using NvxEpi.Abstractions.InputSwitching;
using NvxEpi.Abstractions.Stream;
using NvxEpi.Enums;
using NvxEpi.Extensions;
using NvxEpi.Services.InputSwitching;
using NvxEpi.Services.Utilities;
using PepperDash.Core;
using PepperDash.Core.Logging;
using PepperDash.Essentials.Core;

namespace NvxEpi.Features.Routing;

public class PrimaryStreamRouter : EssentialsDevice, IRoutingMidpointWithFeedback
{
    public PrimaryStreamRouter(string key)
        : base(key)
    {
        InputPorts = new RoutingPortCollection<RoutingInputPort>();
        OutputPorts = new RoutingPortCollection<RoutingOutputPort>();

        AddPostActivationAction(AddFeedbackMatchObjects);
    }

    private void AddFeedbackMatchObjects()
    {
        this.LogVerbose("Updating feedback match objects");

        foreach (var input in InputPorts.Where(ip => ip.Selector is IStreamWithHardware))
        {
            if (input.Selector is not IStreamWithHardware tx)
            {
                continue;
            }

            this.LogVerbose("Updating match object for {key}", this, input.Key);

            tx.Hardware.BaseEvent += (o, a) =>
            {
                if (a.EventId != DMInputEventIds.ServerUrlEventId)
                    return;

                this.LogVerbose("Updating Feedback match object for {input}", this, input.Key);

                this.LogVerbose(
                    "Updating Feedback match object for {input} to {url}",
                    this,
                    input.Key,
                    tx.Hardware.Control.ServerUrlFeedback.StringValue
                );

                input.FeedbackMatchObject = tx.Hardware.Control.ServerUrlFeedback.StringValue;
            };

            input.FeedbackMatchObject = tx.Hardware.Control.ServerUrlFeedback.StringValue;
        }
    }

    public RoutingPortCollection<RoutingInputPort> InputPorts { get; private set; }
    public RoutingPortCollection<RoutingOutputPort> OutputPorts { get; private set; }

    public List<RouteSwitchDescriptor> CurrentRoutes { get; } = new();

    public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
    {
        ExecuteSwitch(null, outputSelector, signalType);
    }

    public void ExecuteSwitch(
        object inputSelector,
        object outputSelector,
        eRoutingSignalType signalType
    )
    {
        try
        {
            if (signalType.Is(eRoutingSignalType.Usb))
            {
                this.LogDebug("Skipping switch with USB signal type {signalType}", signalType);

                return;
            }

            if (signalType.Is(eRoutingSignalType.Audio))
            {
                this.LogDebug(
                    "Executing switch, but its audio only... this route will include video... GOOD LUCK!",
                    this
                );
            }

            this.LogInformation(
                "*** Executing switch: {inputSelector} to {outputSelector} with signal type {signalType} ***",
                inputSelector,
                outputSelector,
                signalType
            );

            // A mock receiver has no hardware to switch: hand it the stream and track the route as for a real one.
            if (outputSelector is IMockStreamReceiver mockRx)
            {
                var mockTx = inputSelector as IStream;
                mockRx.ReceiveStream(mockTx);
                UpdateCurrentRoutes(mockTx, mockRx);
                return;
            }

            var rx = outputSelector as IStreamWithHardware ?? throw new ArgumentNullException("rx");

            var isAudioOnly =
                !signalType.Has(eRoutingSignalType.Video)
                && signalType.Has(eRoutingSignalType.Audio);

            if (isAudioOnly && rx.IsPrimaryAudioOnly())
            {
                RoutePrimaryOnlyAudio(inputSelector as IStream, rx);
                return;
            }

            if (inputSelector is not IStream tx || inputSelector is null)
            {
                TakePendingPrimaryAudio(rx, null, warnIfUnmatched: true);

                rx.ClearStream();

                UpdateCurrentRoutes(null, rx);

                return;
            }

            rx.RouteStream(tx);

            UpdateCurrentRoutes(tx, rx);

            var completesPendingAudio = TakePendingPrimaryAudio(rx, tx, warnIfUnmatched: true);

            if (!signalType.Has(eRoutingSignalType.Audio) && !completesPendingAudio)
                return;

            if (rx is not ICurrentAudioInput audioInputSwitcher)
                return;

            audioInputSwitcher.SetAudioToPrimaryStreamAudio();
        }
        catch (Exception ex)
        {
            Debug.LogMessage(ex, "Error executing route!", this);
        }
    }

    /// <summary>
    /// Audio-only switch to a receiver configured for primary stream audio only. Audio can only
    /// come from the transmitter the receiver is watching, so the video is never changed here.
    /// </summary>
    /// <remarks>
    /// Essentials runs an AudioVideo route as an audio route followed by a video route, so the
    /// audio half arrives while the receiver is still on its previous video source. A request
    /// that doesn't match the current video is remembered and completed if the video then
    /// routes to the same transmitter; otherwise the audio is left unchanged, with one warning
    /// when the video routes elsewhere or is cleared, or after a second if nothing completes it.
    /// </remarks>
    private void RoutePrimaryOnlyAudio(IStream tx, IStreamWithHardware rx)
    {
        // a new audio request replaces the previous one, so the previous one is dropped silently
        TakePendingPrimaryAudio(rx, null, warnIfUnmatched: false);

        if (tx == null)
        {
            this.LogInformation(
                "{rx} is configured for primary stream audio only. Ignoring audio-only clear, video is unchanged",
                rx.Key
            );
            return;
        }

        if (rx is ICurrentStream currentStream && currentStream.CurrentStreamId.IntValue == tx.DeviceId)
        {
            if (rx is ICurrentAudioInput audioInput)
                audioInput.SetAudioToPrimaryStreamAudio();

            return;
        }

        var pending = new PendingPrimaryAudio(tx.Key);

        lock (_pendingPrimaryAudio)
        {
            _pendingPrimaryAudio[rx.Key] = pending;
        }

        this.LogDebug(
            "{rx} is configured for primary stream audio only and is not receiving video from {tx}. Audio is unchanged unless the video routes to {tx}",
            rx.Key,
            tx.Key,
            tx.Key
        );

        // the video half of an AV route runs straight after this, so only warn if the request
        // is still waiting once that has had time to complete it
        pending.Timer.Elapsed += (sender, args) => WarnIfStillPending(rx, pending);
        pending.Timer.Start();
    }

    private void WarnIfStillPending(IStream rx, PendingPrimaryAudio pending)
    {
        lock (_pendingPrimaryAudio)
        {
            if (!_pendingPrimaryAudio.TryGetValue(rx.Key, out var current) || current != pending || pending.Warned)
                return;

            pending.Warned = true;
        }

        LogUnmatchedPrimaryAudio(rx, pending);
    }

    private void LogUnmatchedPrimaryAudio(IStream rx, PendingPrimaryAudio pending)
    {
        this.LogWarning(
            "{rx} is configured for primary stream audio only. Audio from {tx} does not match its video source, leaving audio unchanged",
            rx.Key,
            pending.TxKey
        );
    }

    /// <summary>
    /// Removes any audio-only request remembered for the receiver and returns true if it was for the given transmitter
    /// </summary>
    /// <param name="warnIfUnmatched">
    /// True when a video route or clear is discarding the request: it will never be completed, so warn
    /// (once, the timer may already have warned). False when a newer audio request replaces it.
    /// </param>
    private bool TakePendingPrimaryAudio(IStream rx, IStream tx, bool warnIfUnmatched)
    {
        PendingPrimaryAudio unmatched = null;
        bool matched;

        lock (_pendingPrimaryAudio)
        {
            if (!_pendingPrimaryAudio.TryGetValue(rx.Key, out var pending))
                return false;

            _pendingPrimaryAudio.Remove(rx.Key);
            pending.Timer.Dispose();

            matched = tx != null && pending.TxKey == tx.Key;

            if (!matched && warnIfUnmatched && !pending.Warned)
            {
                pending.Warned = true;
                unmatched = pending;
            }
        }

        if (unmatched != null)
            LogUnmatchedPrimaryAudio(rx, unmatched);

        return matched;
    }

    private readonly Dictionary<string, PendingPrimaryAudio> _pendingPrimaryAudio = new();

    /// <summary>
    /// An audio-only request waiting for a primary-only receiver's video to route to its transmitter
    /// </summary>
    private sealed class PendingPrimaryAudio
    {
        public PendingPrimaryAudio(string txKey)
        {
            TxKey = txKey;
            Timer = new System.Timers.Timer(1000) { AutoReset = false };
        }

        public string TxKey { get; }

        public System.Timers.Timer Timer { get; }

        /// <summary>
        /// Set under the dictionary lock once the unmatched-request warning has been logged
        /// </summary>
        public bool Warned { get; set; }
    }

    private void UpdateCurrentRoutes(IStream tx, IStream rx)
    {
        RouteSwitchDescriptor descriptor;

        descriptor = GetRouteDescriptorByOutputPort(rx);

        var inputPort = GetRoutingInputPortForSelector(tx);

        var outputPort = GetRoutingOutputPortForSelector(rx);

        if (outputPort is null)
        {
            Debug.LogMessage(
                Serilog.Events.LogEventLevel.Warning,
                "Unable to find port for {rx}",
                this,
                rx.Key
            );
            return;
        }

        if (descriptor is null && outputPort is not null)
        {
            descriptor = new(outputPort, inputPort);

            CurrentRoutes.Add(descriptor);
        }
        else
        {
            descriptor.InputPort = inputPort;
        }

        RouteChanged?.Invoke(this, descriptor);
    }

    private RouteSwitchDescriptor GetRouteDescriptorByOutputPort(IStream rx)
    {
        return CurrentRoutes.FirstOrDefault(rd =>
        {
            if (rd.OutputPort?.Selector is not IStream selector)
            {
                return false;
            }

            return selector.Key == rx.Key;
        });
    }

    private RoutingInputPort GetRoutingInputPortForSelector(IStream tx)
    {
        if (tx == null)
            return null;

        return InputPorts.FirstOrDefault(ip =>
        {
            if (ip.Selector is not IStream selector)
            {
                return false;
            }

            return selector.Key == tx.Key;
        });
    }

    private RoutingOutputPort GetRoutingOutputPortForSelector(IStream rx)
    {
        if (rx == null)
            return null;

        return OutputPorts.FirstOrDefault(ip =>
        {
            if (ip.Selector is not IStream selector)
            {
                return false;
            }

            return selector.Key == rx.Key;
        });
    }

    protected override bool CustomActivate()
    {
        _transmitters ??= GetTransmitterDictionary();

        _receivers ??= GetReceiverDictionary();

        _transmitters
            .Values.ToList()
            .ForEach(tx =>
            {
                var streamRoutingPort = tx.OutputPorts[SwitcherForStreamOutput.Key];
                if (streamRoutingPort == null)
                    return;

                var input = new RoutingInputPort(
                    GetInputPortKeyForTx(tx),
                    eRoutingSignalType.AudioVideo,
                    eRoutingPortConnectionType.Streaming,
                    tx,
                    this
                );

                InputPorts.Add(input);
            });

        _receivers
            .Values.ToList()
            .ForEach(rx =>
            {
                var streamRoutingPort = rx.InputPorts[DeviceInputEnum.Stream.Name];
                if (streamRoutingPort == null)
                    return;

                var output = new RoutingOutputPort(
                    GetOutputPortKeyForRx(rx),
                    eRoutingSignalType.AudioVideo,
                    eRoutingPortConnectionType.Streaming,
                    rx,
                    this
                );

                OutputPorts.Add(output);

                if (rx is IStreamWithHardware rxHardware)
                {
                    Debug.LogMessage(
                        Serilog.Events.LogEventLevel.Debug,
                        "Subscribing to base event for {key}",
                        this,
                        rxHardware.Key
                    );

                    rxHardware.Hardware.BaseEvent += (o, a) => HandleRouteUpdate(rxHardware, a);
                }
            });

        return base.CustomActivate();
    }

    private void HandleRouteUpdate(IStreamWithHardware device, BaseEventArgs args)
    {
        switch (args.EventId)
        {
            case DMInputEventIds.ServerUrlEventId:
                {
                    if (device == null)
                    {
                        Debug.LogMessage(
                            Serilog.Events.LogEventLevel.Information,
                            "Device is null",
                            this
                        );

                        return;
                    }

                    var currentUrl = device.Hardware.Control.ServerUrlFeedback.StringValue;

                    Debug.LogMessage(
                        Serilog.Events.LogEventLevel.Verbose,
                        "Received Server URL event {deviceKey};{eventId}:{serverUrl}",
                        this,
                        device?.Key,
                        args.EventId,
                        currentUrl
                    );

                    var existingRoute = CurrentRoutes.FirstOrDefault(
                        (cr) => (cr.OutputPort.Selector as IKeyed)?.Key == device.Key
                    );

                    if (string.IsNullOrEmpty(currentUrl) && existingRoute != null)
                    {
                        Debug.LogMessage(
                            Serilog.Events.LogEventLevel.Verbose,
                            "Removing route {currentRoute}",
                            this,
                            existingRoute
                        );

                        CurrentRoutes.Remove(existingRoute);

                        RouteChanged?.Invoke(this, null);
                        break;
                    }

                    var inputPort = InputPorts.FirstOrDefault(ip =>
                    {
                        Debug.LogMessage(
                            Serilog.Events.LogEventLevel.Debug,
                            "Checking {currentUrl} against {feedbackMatchObject}",
                            this,
                            currentUrl,
                            ip.FeedbackMatchObject
                        );
                        return ip.FeedbackMatchObject != null
                            && ip.FeedbackMatchObject.Equals(currentUrl);
                    });

                    if (inputPort == null && existingRoute != null)
                    {
                        Debug.LogMessage(
                            Serilog.Events.LogEventLevel.Information,
                            "No input port found for URL {currentUrl}",
                            this,
                            currentUrl
                        );

                        Debug.LogMessage(
                            Serilog.Events.LogEventLevel.Verbose,
                            "Removing route {currentRoute}",
                            this,
                            existingRoute
                        );

                        CurrentRoutes.Remove(existingRoute);

                        RouteChanged?.Invoke(this, null);

                        break;
                    }

                    if (existingRoute != null)
                    {
                        existingRoute.InputPort = inputPort;

                        RouteChanged?.Invoke(this, existingRoute);
                        return;
                    }

                    if (inputPort == null)
                    {
                        Debug.LogMessage(
                            Serilog.Events.LogEventLevel.Information,
                            "No input port found for URL {currentUrl}",
                            this,
                            currentUrl
                        );
                        return;
                    }

                    var outputPort = OutputPorts.FirstOrDefault(op =>
                        (op.Selector as IKeyed)?.Key == device.Key
                    );

                    if (outputPort == null)
                    {
                        Debug.LogMessage(
                            Serilog.Events.LogEventLevel.Information,
                            "No output port found for {deviceKey}",
                            this,
                            device.Key
                        );
                        break;
                    }

                    var route = new RouteSwitchDescriptor(outputPort, inputPort);

                    CurrentRoutes.Add(route);

                    RouteChanged?.Invoke(this, route);

                    break;
                }
        }
    }

    public static string GetInputPortKeyForTx(IStream tx)
    {
        return tx.Key + "-Stream";
    }

    public static string GetOutputPortKeyForRx(IStream rx)
    {
        return rx.Key + "-StreamOutput";
    }

    public static void Route(int txId, int rxId)
    {
        if (rxId == 0)
            return;

        var rx = GetRxById(rxId);
        if (rx == null)
            return;

        Route(txId, rx);
    }

    public static IStreamWithHardware GetRxById(int rxId)
    {
        return _receivers
            .Values.OfType<IStreamWithHardware>()
            .FirstOrDefault(x => x.DeviceId == rxId);
    }

    public static IStream GetTxById(int txId)
    {
        return _transmitters.Values.FirstOrDefault(x => x.DeviceId == txId);
    }

    public static void Route(int txId, IStreamWithHardware rx)
    {
        if (rx.IsTransmitter)
            throw new ArgumentException("rx device is transmitter");

        if (txId == 0)
        {
            rx.ClearStream();
            return;
        }

        var tx = GetTxById(txId);
        if (tx == null)
            return;

        rx.RouteStream(tx);
    }

    public static void Route(string txName, IStreamWithHardware rx)
    {
        if (rx.IsTransmitter)
            throw new ArgumentException("rx device is transmitter");

        if (string.IsNullOrEmpty(txName))
            return;

        if (txName.Equals(NvxGlobalRouter.RouteOff, StringComparison.OrdinalIgnoreCase))
        {
            rx.ClearStream();
            return;
        }

        if (_transmitters.TryGetValue(txName, out IStream txByName))
        {
            rx.RouteStream(txByName);
            return;
        }

        var txByKey = _transmitters.Values.FirstOrDefault(x =>
            x.Key.Equals(txName, StringComparison.OrdinalIgnoreCase)
        );

        if (txByKey == null)
            return;

        rx.RouteStream(txByKey);
    }

    private static Dictionary<string, IStream> _receivers;
    private static Dictionary<string, IStream> _transmitters;

    public event RouteChangedEventHandler RouteChanged;

    private static Dictionary<string, IStream> GetTransmitterDictionary()
    {
        return DeviceManager
            .AllDevices.OfType<IStream>()
            .Where(device => device.IsTransmitter)
            .ToDictionary(device => device.Key, stream => stream);
    }

    private static Dictionary<string, IStream> GetReceiverDictionary()
    {
        return DeviceManager
            .AllDevices.OfType<IStream>()
            .Where(device => !device.IsTransmitter)
            .ToDictionary(device => device.Key, stream => stream);
    }
}
