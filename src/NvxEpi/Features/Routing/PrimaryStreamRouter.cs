using System;
using System.Collections.Concurrent;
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
                AddRoutesWaitingFor(input);
            };

            input.FeedbackMatchObject = tx.Hardware.Control.ServerUrlFeedback.StringValue;
            AddRoutesWaitingFor(input);
        }
    }

    /// <summary>
    /// Adds the route of each receiver that reported this transmitter's stream before the transmitter had
    /// reported it, as happens when a program starts with routes already up.
    /// </summary>
    /// <remarks>Only receivers with no route listed: one listed as cleared may still report its old stream.</remarks>
    private void AddRoutesWaitingFor(RoutingInputPort inputPort)
    {
        if (inputPort.FeedbackMatchObject is not string url || string.IsNullOrEmpty(url))
            return;

        foreach (var outputPort in OutputPorts)
        {
            if (outputPort.Selector is not IStreamWithHardware rx
                || _routes.ContainsKey(outputPort.Key)
                || rx.Hardware.Control.ServerUrlFeedback.StringValue != url)
                continue;

            this.LogDebug("{rx} was already receiving {tx}", rx.Key, inputPort.Key);
            RouteChanged?.Invoke(this, SetRoute(outputPort, inputPort));
        }
    }

    public RoutingPortCollection<RoutingInputPort> InputPorts { get; private set; }
    public RoutingPortCollection<RoutingOutputPort> OutputPorts { get; private set; }

    // By output port key. Each receiver reports its stream on its own thread, so several can change this at once.
    private readonly ConcurrentDictionary<string, RouteSwitchDescriptor> _routes = new();

    /// <summary>
    /// The routes at this moment. A copy, so it can be read while receivers are still reporting.
    /// </summary>
    public List<RouteSwitchDescriptor> CurrentRoutes => _routes.Values.ToList();

    private RouteSwitchDescriptor SetRoute(RoutingOutputPort outputPort, RoutingInputPort inputPort) =>
        _routes.AddOrUpdate(
            outputPort.Key,
            _ => new RouteSwitchDescriptor(outputPort, inputPort),
            (_, route) =>
            {
                route.InputPort = inputPort;
                return route;
            });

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

            if (inputSelector is not IStream tx || inputSelector is null)
            {
                rx.ClearStream();

                UpdateCurrentRoutes(null, rx);

                return;
            }

            rx.RouteStream(tx);

            UpdateCurrentRoutes(tx, rx);

            if (!signalType.Has(eRoutingSignalType.Audio))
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

    private void UpdateCurrentRoutes(IStream tx, IStream rx)
    {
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

        RouteChanged?.Invoke(this, SetRoute(outputPort, inputPort));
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

                    var outputPort = GetRoutingOutputPortForSelector(device);

                    RouteSwitchDescriptor existingRoute = null;

                    if (outputPort != null)
                        _routes.TryGetValue(outputPort.Key, out existingRoute);

                    if (string.IsNullOrEmpty(currentUrl) && existingRoute != null)
                    {
                        Debug.LogMessage(
                            Serilog.Events.LogEventLevel.Verbose,
                            "Removing route {currentRoute}",
                            this,
                            existingRoute
                        );

                        _routes.TryRemove(outputPort.Key, out _);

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

                        _routes.TryRemove(outputPort.Key, out _);

                        RouteChanged?.Invoke(this, null);

                        break;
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

                    RouteChanged?.Invoke(this, SetRoute(outputPort, inputPort));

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
