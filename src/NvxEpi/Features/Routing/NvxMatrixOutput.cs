using System;
using System.Collections.Generic;
using System.Linq;
using Crestron.SimplSharpPro.DM;
using NvxEpi.Abstractions.Stream;
using NvxEpi.Devices;
using NvxEpi.Extensions;
using PepperDash.Core;
using PepperDash.Essentials.Core;
using PepperDash.Essentials.Core.Routing;

namespace NvxEpi.Features.Routing;

public class NvxMatrixOutput : INvxOutputSlot
{
    private readonly NvxBaseDevice _device;

    public NvxMatrixOutput(NvxBaseDevice device)
    {
        try
        {
            _device = device;

            _device.CurrentStreamId.OutputChange += OnPrimaryOutputChange;

            _device.CurrentSecondaryAudioStreamId.OutputChange += OnSecondaryAudioOutputChange;

            // The active source, and the configured one: either can change without the other.
            _device.CurrentAudioInputValue.OutputChange += (sender, args) => UpdateAudioRoute();

            if (_device.Hardware != null)
            {
                _device.Hardware.BaseEvent += (sender, args) =>
                {
                    if (args.EventId == DMInputEventIds.AudioSourceEventId)
                        UpdateAudioRoute();
                };
            }
        }
        catch (Exception ex)
        {
            Debug.LogMessage(ex, "Exception creating NvxMatrixOutput {ex}", this, ex.Message);
        }
    }

    public string RxDeviceKey => _device.Key;

    public BoolFeedback IsOnline => _device.IsOnline;

    private readonly Dictionary<eRoutingSignalType, INvxInputSlot> currentRoutes = new()
    {
        {eRoutingSignalType.Audio, default },
        {eRoutingSignalType.Video, default },
        {eRoutingSignalType.Usb, default },
    };

    public IStreamWithHardware Device => _device;

    private void OnPrimaryOutputChange(object sender, FeedbackEventArgs args)
    {
        var parent = NvxGlobalRouter.Instance;

        var inputSlot = parent.InputSlots.Values.FirstOrDefault(input => input.SlotNumber == args.IntValue);

        Debug.LogMessage(Serilog.Events.LogEventLevel.Verbose, "Video: Found input slot {inputSlot} for {inputNumber}", this, inputSlot?.Key ?? "null", args.IntValue);

        SetInputRoute(eRoutingSignalType.Video, inputSlot);

        UpdateAudioRoute();
    }

    private void OnSecondaryAudioOutputChange(object sender, FeedbackEventArgs args)
    {
        var parent = NvxGlobalRouter.Instance;

        var inputSlot = parent.InputSlots.Values.FirstOrDefault(input => input.SlotNumber == args.IntValue);

        Debug.LogMessage(Serilog.Events.LogEventLevel.Verbose, "Audio: Found input slot {inputSlot} for {inputNumber}", this, inputSlot?.Key ?? "null", args.IntValue);

        SetInputRoute(eRoutingSignalType.AudioVideo, inputSlot);

        UpdateAudioRoute();
    }

    /// <summary>
    /// Audio follows the secondary audio stream when NAX audio is selected and the primary stream
    /// when primary stream audio is playing. A local input reports no matrix source.
    /// </summary>
    /// <remarks>
    /// Read from the selected source, not from whether the NAX stream is up: a NAX stream that is
    /// reconnecting is still the receiver's audio, and must not be reported as the video source.
    /// </remarks>
    private void UpdateAudioRoute()
    {
        var audioSlotNumber = _device.GetStreamAudioSourceId(_device.CurrentStreamId.IntValue) ?? 0;

        var inputSlot = NvxGlobalRouter.Instance.InputSlots.Values.FirstOrDefault(input => input.SlotNumber == audioSlotNumber);

        if (currentRoutes.TryGetValue(eRoutingSignalType.Audio, out var currentAudioSlot) && currentAudioSlot == inputSlot)
            return;

        SetInputRoute(eRoutingSignalType.Audio, inputSlot);
    }

    private void SetInputRoute(eRoutingSignalType type, INvxInputSlot input)
    {
        if (currentRoutes.ContainsKey(type))
        {
            currentRoutes[type] = input;

            OutputSlotChanged?.Invoke(this, new EventArgs());

            return;
        }

        currentRoutes.Add(type, input);

        OutputSlotChanged?.Invoke(this, new EventArgs());
    }

    public Dictionary<eRoutingSignalType, INvxInputSlot> CurrentRoutes => currentRoutes;

    // IRoutingOutputSlotInfo view of CurrentRoutes - input slot key per signal type.
    public IReadOnlyDictionary<eRoutingSignalType, string> CurrentRouteInputKeys =>
        currentRoutes.Where(kvp => kvp.Value != null).ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Key);

    public int SlotNumber => _device.DeviceId;

    public eRoutingSignalType SupportedSignalTypes => eRoutingSignalType.AudioVideo;

    public string Name => _device.Name;

    public string Key => $"{_device.Key}";

    public bool IsEnabled => _device.IsEnabled;

    public event EventHandler OutputSlotChanged;
}
