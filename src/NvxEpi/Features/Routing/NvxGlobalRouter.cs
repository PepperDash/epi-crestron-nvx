using System;
using System.Collections.Generic;
using System.Linq;
using Crestron.SimplSharpPro.DM.Streaming;
using NvxEpi.Abstractions;
using NvxEpi.Abstractions.SecondaryAudio;
using NvxEpi.Abstractions.Stream;
using NvxEpi.Devices;
using NvxEpi.Extensions;
using NvxEpi.Services.TieLines;
using NvxEpi.Services.Utilities;
using PepperDash.Core;
using PepperDash.Core.Logging;
using PepperDash.Essentials.Core;
using PepperDash.Essentials.Core.Routing;

namespace NvxEpi.Features.Routing;

public class NvxGlobalRouter : EssentialsDevice, IRoutingMidpointWithFeedback, IHasNamedRoutingSlots
{
    private static readonly NvxGlobalRouter _instance = new();

    public const string InstanceKey = "NvxRouter";
    public const string RouteOff = "$off";
    public const string NoSourceText = "No Source";

    public IRoutingMidpointWithFeedback PrimaryStreamRouter { get; private set; }
    public IRoutingMidpointWithFeedback SecondaryAudioRouter { get; private set; }

    public IRoutingMidpointWithFeedback UsbRouter { get; private set; }

    public event RouteChangedEventHandler RouteChanged;

    private NvxGlobalRouter()
        : base(InstanceKey)
    {
        PrimaryStreamRouter = new PrimaryStreamRouter(Key + "-PrimaryStream");
        SecondaryAudioRouter = new SecondaryAudioRouter(Key + "-SecondaryAudio");
        UsbRouter = new UsbRouter(Key + "-Usb");

        // Forward each sub-router's RouteChanged through this device's own event -
        // preserves the real per-router tracking rather than inventing a parallel one.
        PrimaryStreamRouter.RouteChanged += (sender, route) => RouteChanged?.Invoke(this, route);
        SecondaryAudioRouter.RouteChanged += (sender, route) => RouteChanged?.Invoke(this, route);
        UsbRouter.RouteChanged += (sender, route) => RouteChanged?.Invoke(this, route);

        InputPorts = new RoutingPortCollection<RoutingInputPort>();
        OutputPorts = new RoutingPortCollection<RoutingOutputPort>();

        DeviceManager.AddDevice(PrimaryStreamRouter);
        DeviceManager.AddDevice(SecondaryAudioRouter);
        DeviceManager.AddDevice(UsbRouter);

        AddPostActivationAction(BuildTieLines);

        AddPostActivationAction(BuildMatrixRouting);

        //InputSlots = new Dictionary<string, INvxInputSlot>();
        //OutputSlots = new Dictionary<string, INvxOutputSlot>();
    }

    public static NvxGlobalRouter Instance
    {
        get { return _instance; }
    }

    private static void BuildTieLines()
    {
        var transmitters = DeviceManager
            .AllDevices.OfType<INvxDevice>()
            .Where(t => t.IsTransmitter)
            .ToList();

        TieLineConnector.AddTieLinesForTransmitters(transmitters);

        var receivers = DeviceManager
            .AllDevices.OfType<INvxDevice>()
            .Where(t => !t.IsTransmitter)
            .ToList();

        TieLineConnector.AddTieLinesForReceivers(receivers);

        var audioTransmitters = DeviceManager
            .AllDevices.OfType<INvxDevice>()
            .Where(t => t.IsTransmitter)
            .ToList();

        TieLineConnector.AddTieLinesForAudioTransmitters(audioTransmitters);

        var audioReceivers = DeviceManager
            .AllDevices.OfType<INvxDevice>()
            .Where(t => !t.IsTransmitter)
            .ToList();

        TieLineConnector.AddTieLinesForAudioReceivers(audioReceivers);
    }

    public RoutingPortCollection<RoutingInputPort> InputPorts { get; private set; }
    public RoutingPortCollection<RoutingOutputPort> OutputPorts { get; private set; }

    public void ExecuteSwitch(
        object inputSelector,
        object outputSelector,
        eRoutingSignalType signalType
    )
    {
        // Selector may be the port's real stream object or, from mobile control's matrix routing,
        // the named slot key (= slot Key) - resolve back to the transmitter/receiver device before
        // delegating, or the sub-routers' casts silently drop the switch.
        var resolvedInput = ResolveInputSelector(inputSelector);
        var resolvedOutput = ResolveOutputSelector(outputSelector);

        if (outputSelector is string && resolvedOutput is NvxBaseDevice receiver)
        {
            ExecuteMatrixSwitch(resolvedInput, receiver, signalType);
            return;
        }

        if (signalType.Has(eRoutingSignalType.Video))
            PrimaryStreamRouter.ExecuteSwitch(resolvedInput, resolvedOutput, signalType);

        if (
            signalType.Has(eRoutingSignalType.Audio)
            || signalType.Has(eRoutingSignalType.AudioVideo)
        )
            SecondaryAudioRouter.ExecuteSwitch(resolvedInput, resolvedOutput, signalType);

        if (signalType.HasFlag(eRoutingSignalType.Usb))
            UsbRouter.ExecuteSwitch(resolvedInput, resolvedOutput, signalType);
    }

    /// <summary>
    /// Routes a named output slot, changing only the signals the route carries: a video-only route
    /// leaves the receiver's audio on its current source, and an audio-only route leaves its video.
    /// A null input clears.
    /// </summary>
    private void ExecuteMatrixSwitch(object input, NvxBaseDevice receiver, eRoutingSignalType signalType)
    {
        this.LogInformation(
            "Matrix route: {input} to {output}, {signalType}",
            (input as IKeyed)?.Key ?? "none",
            receiver.Key,
            signalType
        );

        if (receiver.IsPrimaryAudioOnly())
        {
            ExecutePrimaryOnlyMatrixSwitch(input, receiver, signalType);
            return;
        }

        var routeVideo = signalType.Has(eRoutingSignalType.Video);
        var routeAudio = signalType.Has(eRoutingSignalType.Audio);

        if (routeVideo)
        {
            if (!routeAudio)
                HoldAudio(receiver);

            // Given audio as well, the primary stream router selects primary stream audio just before
            // the secondary router selects NAX, and a receiver can settle on either one. So it is
            // only asked for audio when the transmitter has no NAX stream to offer.
            var hasNaxStream = input is ISecondaryAudioStream tx
                && !string.IsNullOrEmpty(tx.TxAudioAddress.StringValue);

            PrimaryStreamRouter.ExecuteSwitch(
                input,
                receiver,
                routeAudio && !hasNaxStream ? eRoutingSignalType.AudioVideo : eRoutingSignalType.Video
            );
        }

        if (routeAudio)
        {
            SecondaryAudioRouter.ExecuteSwitch(input, receiver, eRoutingSignalType.Audio);

            // Clearing the NAX subscription alone would leave primary stream audio playing.
            if (input is null && !routeVideo)
                receiver.SetAudioToSecondaryStreamAudio();
        }

        if (signalType.HasFlag(eRoutingSignalType.Usb))
            UsbRouter.ExecuteSwitch(input, receiver, signalType);
    }

    /// <summary>
    /// Routes a named output slot on a receiver configured for primary stream audio only
    /// ("audioMode": "primaryOnly"). Its audio can only be the primary stream of the transmitter
    /// it is watching, so NAX is never used:
    /// - An audio-and-video route selects primary stream audio, so the audio follows the video.
    /// - A video-only route moves the video. Primary stream audio follows it; audio from a local
    ///   input stays where it is.
    /// - An audio-only route selects primary stream audio when its source is the current video
    ///   source, and otherwise leaves the audio unchanged with a warning.
    /// - An audio-only clear can't silence the receiver without NAX, so it leaves the audio unchanged.
    /// </summary>
    private void ExecutePrimaryOnlyMatrixSwitch(object input, NvxBaseDevice receiver, eRoutingSignalType signalType)
    {
        var routeVideo = signalType.Has(eRoutingSignalType.Video);
        var routeAudio = signalType.Has(eRoutingSignalType.Audio);

        if (routeVideo)
        {
            PrimaryStreamRouter.ExecuteSwitch(
                input,
                receiver,
                routeAudio ? eRoutingSignalType.AudioVideo : eRoutingSignalType.Video
            );
        }
        else if (routeAudio)
        {
            if (input is null)
            {
                this.LogWarning(
                    "{device} is configured for primary stream audio only and cannot silence its audio without clearing its video, leaving audio unchanged",
                    receiver.Key
                );
            }
            else if (input is IStream tx && receiver.CurrentStreamId.IntValue == tx.DeviceId)
            {
                receiver.SetAudioToPrimaryStreamAudio();
            }
            else
            {
                this.LogWarning(
                    "{device} is configured for primary stream audio only. Audio from {input} does not match its video source, leaving audio unchanged",
                    receiver.Key,
                    (input as IKeyed)?.Key ?? input
                );
            }
        }

        if (signalType.HasFlag(eRoutingSignalType.Usb))
            UsbRouter.ExecuteSwitch(input, receiver, signalType);
    }

    /// <summary>
    /// Called before a video-only route. Audio taken from the primary stream would change with the
    /// video, so it is moved to the same transmitter's NAX stream first, or to NAX with no stream
    /// subscribed when nothing is playing.
    /// </summary>
    private void HoldAudio(NvxBaseDevice receiver)
    {
        try
        {
            // The commanded source is checked before any reported one: an audio route made just
            // before this one has not been reported back yet, and must not be undone.
            if (receiver.Hardware?.DmNaxRouting?.DmNaxReceive == null
                || receiver.Hardware.Control.AudioSource == DmNvxControl.eAudioSource.DmNaxAudio)
                return;

            // On NAX from before the program started. Command it, so that it still counts as set to
            // NAX while the active source is unsettled by the video switch.
            if (receiver.IsSetToNaxAudio()
                || receiver.Hardware.Control.ActiveAudioSourceFeedback == DmNvxControl.eAudioSource.DmNaxAudio)
            {
                receiver.SetAudioToSecondaryStreamAudio();
                return;
            }

            var sourceId = receiver.GetStreamAudioSourceId(receiver.CurrentStreamId.IntValue);

            // Local input: not affected by the video route.
            if (sourceId == null)
                return;

            var transmitter = sourceId == 0
                ? null
                : InputSlots.Values.OfType<NvxMatrixInput>().FirstOrDefault(i => i.SlotNumber == sourceId);

            if (transmitter != null)
            {
                SecondaryAudioRouter.ExecuteSwitch(
                    DeviceManager.GetDeviceForKey(transmitter.TxDeviceKey),
                    receiver,
                    eRoutingSignalType.Audio
                );
                return;
            }

            // Streaming from something the matrix can't identify: leave its audio alone.
            if (!string.IsNullOrEmpty(receiver.Hardware.Control.ServerUrlFeedback.StringValue))
                return;

            receiver.ClearSecondaryStream();
            receiver.SetAudioToSecondaryStreamAudio();
        }
        catch (Exception ex)
        {
            this.LogError("Unable to hold audio on {output}: {message}", receiver.Key, ex.Message);
            this.LogDebug(ex, "Stack trace: ");
        }
    }

    public void ClearRoute(object outputSelector, eRoutingSignalType signalType)
    {
        var resolvedOutput = ResolveOutputSelector(outputSelector);

        if (outputSelector is string && resolvedOutput is NvxBaseDevice receiver)
        {
            ExecuteMatrixSwitch(null, receiver, signalType);
            return;
        }

        if (signalType.Has(eRoutingSignalType.Video))
            PrimaryStreamRouter.ClearRoute(resolvedOutput, signalType);

        if (
            signalType.Has(eRoutingSignalType.Audio)
            || signalType.Has(eRoutingSignalType.AudioVideo)
        )
            SecondaryAudioRouter.ClearRoute(resolvedOutput, signalType);

        if (signalType.HasFlag(eRoutingSignalType.Usb))
            UsbRouter.ClearRoute(resolvedOutput, signalType);
    }

    // Non-string selectors (the EISC bridge path, which already passes the real device) pass
    // through unchanged; an unmatched key also passes through so the sub-router reports/rejects
    // it the same way it always has. NvxMatrixClearInput's TxDeviceKey is empty, which
    // GetDeviceForKey resolves to null - the "clear this output" input the sub-routers expect.
    private object ResolveInputSelector(object selector)
    {
        if (selector is not string key)
            return selector;

        return InputSlots.TryGetValue(key, out var slot)
            ? DeviceManager.GetDeviceForKey(slot.TxDeviceKey)
            : selector;
    }

    private object ResolveOutputSelector(object selector)
    {
        if (selector is not string key)
            return selector;

        return OutputSlots.TryGetValue(key, out var slot)
            ? DeviceManager.GetDeviceForKey(slot.RxDeviceKey)
            : selector;
    }

    public List<RouteSwitchDescriptor> CurrentRoutes =>
        PrimaryStreamRouter.CurrentRoutes
            .Concat(SecondaryAudioRouter.CurrentRoutes)
            .Concat(UsbRouter.CurrentRoutes)
            .ToList();

    public void ExecuteNumericSwitch(ushort input, ushort output, eRoutingSignalType type)
    {
        throw new NotImplementedException("Execute Numeric Switch");
    }

    private Dictionary<string, INvxInputSlot> _inputSlots = new();
    private Dictionary<string, INvxOutputSlot> _outputSlots = new();
    public Dictionary<string, INvxInputSlot> InputSlots => _inputSlots.Where(kvp =>

            kvp.Value is NvxMatrixClearInput

            || kvp.Value is NvxMockMatrixInput

            || (kvp.Value is NvxMatrixInput input && input.IsEnabled))

        .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);

    public Dictionary<string, INvxOutputSlot> OutputSlots => _outputSlots.Where(
        kvp => kvp.Value is NvxMockMatrixOutput
            || (kvp.Value is NvxMatrixOutput output && output.IsEnabled))
            .ToDictionary(
                kvp => kvp.Key,
                kvp => kvp.Value);

    // IHasNamedRoutingSlots view of the plugin-local slot dictionaries above. IReadOnlyDictionary
    // has no value-type variance, so the values are converted, not cast.
    IReadOnlyDictionary<string, IRoutingSlotInfo> IHasNamedRoutingSlots.InputSlots =>
        InputSlots.ToDictionary(kvp => kvp.Key, kvp => (IRoutingSlotInfo)kvp.Value);
    IReadOnlyDictionary<string, IRoutingOutputSlotInfo> IHasNamedRoutingSlots.OutputSlots =>
        OutputSlots.ToDictionary(kvp => kvp.Key, kvp => (IRoutingOutputSlotInfo)kvp.Value);


    private void BuildMatrixRouting()
    {
        try
        {
            _inputSlots = DeviceManager
                .AllDevices.OfType<NvxBaseDevice>()
                .Where(t => t.IsTransmitter)
                .Select(t =>
                {
                    return new NvxMatrixInput(t);
                })
                .Cast<INvxInputSlot>()
                .ToDictionary(i => i.Key, i => i);

            var mockInputSlots = DeviceManager
                .AllDevices.OfType<NvxMockDevice>()
                .Where(md => md.IncludeInMatrixRouting && md.IsTransmitter)
                .Select(md =>
                {
                    return new NvxMockMatrixInput(md);
                })
                .Cast<INvxInputSlot>()
                .ToDictionary(i => i.Key, i => i);

            this.LogDebug("Mock Device inputs: {count}", mockInputSlots.Count);
            this.LogDebug("Real Device inputs: {count}", _inputSlots.Count);

            foreach (var kvp in mockInputSlots)
            {
                _inputSlots[kvp.Key] = kvp.Value;
            }

            this.LogDebug("Total input: {count}", _inputSlots.Count);

            var clearInput = new NvxMatrixClearInput();

            _inputSlots.Add(clearInput.Key, clearInput);

            _outputSlots = DeviceManager
                .AllDevices.OfType<NvxBaseDevice>()
                .Where(t => !t.IsTransmitter)
                .Select((t) => new NvxMatrixOutput(t))
                .Cast<INvxOutputSlot>()
                .ToDictionary(t => t.Key, t => t);

            var mockOutputSlots = DeviceManager
                .AllDevices.OfType<NvxMockDevice>()
                .Where(md => md.IncludeInMatrixRouting && !md.IsTransmitter)
                .Select(md => new NvxMockMatrixOutput(md))
                .Cast<INvxOutputSlot>()
                .ToDictionary(o => o.Key, o => o);

            this.LogDebug("Mock Device outputs: {count}", mockOutputSlots.Count);
            this.LogDebug("Real Device outputs: {count}", _outputSlots.Count);

            foreach (var kvp in mockOutputSlots)
            {
                _outputSlots[kvp.Key] = kvp.Value;
            }
        }
        catch (Exception ex)
        {
            Debug.LogMessage(ex, "Exception building MatrixRouting: {message}", this, ex.Message);
        }
    }

    public void Route(string inputSlotKey, string outputSlotKey, eRoutingSignalType type)
    {
        if (!InputSlots.TryGetValue(inputSlotKey, out var inputSlot))
        {
            this.LogError("Unable to find input slot with key {0}", inputSlotKey);
            return;
        }

        if (!OutputSlots.TryGetValue(outputSlotKey, out var outputSlot))
        {
            this.LogError("Unable to find output slot with key {0}", outputSlotKey);
            return;
        }

        // A mock receiver has no hardware: route through the primary stream router, which hands the mock the
        // stream and records the route. Mocks have no separate secondary audio, so only video is routed.
        if (outputSlot is NvxMockMatrixOutput mockOutput)
        {
            if (type.Has(eRoutingSignalType.Video))
            {
                PrimaryStreamRouter.ExecuteSwitch(
                    DeviceManager.GetDeviceForKey(inputSlot.TxDeviceKey),
                    mockOutput.Device,
                    eRoutingSignalType.Video
                );
            }

            return;
        }

        if (outputSlot is not NvxMatrixOutput output)
        {
            Debug.LogMessage(
                Serilog.Events.LogEventLevel.Error,
                "Output with key {key} is not NvxMatrixOutput",
                this,
                outputSlotKey
            );
            return;
        }

        var outputDevice = output.Device;

        if (outputDevice == null)
        {
            this.LogError("Unable to get device to route");
            return;
        }

        if (type.Has(eRoutingSignalType.Video))
        {
            // using namespace to qualify type as `Route` is a static method
            Routing.PrimaryStreamRouter.Route(inputSlot.SlotNumber, outputDevice);
        }

        if (
            (type.Has(eRoutingSignalType.AudioVideo) || type.Has(eRoutingSignalType.Audio))
            && outputDevice is ISecondaryAudioStreamWithHardware audioOutput
        )
        {
            // using namespace to qualify type as `Route` is a static method
            Routing.SecondaryAudioRouter.Route(inputSlot.SlotNumber, audioOutput);
        }
    }
}
