using System;
using System.Collections.Generic;
using System.Threading;
using Crestron.SimplSharpPro.DM.Streaming;
using NvxEpi.Devices;
using NvxEpi.Extensions;
using PepperDash.Core.Logging;

namespace NvxEpi.Features.Routing;

/// <summary>
/// Checks, after a route, that a receiver set to NAX audio is playing it, and sends the audio route
/// again when it is not.
/// </summary>
/// <remarks>
/// A receiver given an audio route and a video route together can settle on the audio of the video
/// stream and stay there, while reporting the NAX subscription it was asked for. The same audio route
/// sent again on its own is taken.
/// </remarks>
internal sealed class NaxAudioCheck
{
    private const int IntervalMs = 3000;

    // A receiver can move off NAX well after the video has switched, so it is watched for a while
    // rather than until it is first right.
    private const int Checks = 5;

    private readonly Dictionary<string, Timer> _timers = new();
    private readonly object _lock = new();

    /// <summary>
    /// Runs a change to a receiver's audio, so that a check cannot put the old route back over it.
    /// </summary>
    public void Change(Action change)
    {
        lock (_lock)
            change();
    }

    /// <summary>Watches a receiver that has just been routed, in place of any earlier watch.</summary>
    public void Watch(NvxBaseDevice receiver)
    {
        lock (_lock)
        {
            Stop(receiver.Key);

            var remaining = Checks;
            Timer timer = null;
            timer = new Timer(_ =>
            {
                lock (_lock)
                {
                    // Replaced by a newer route while this was waiting for the lock.
                    if (!_timers.TryGetValue(receiver.Key, out var current) || current != timer)
                        return;

                    Check(receiver);

                    if (--remaining <= 0)
                        Stop(receiver.Key);
                }
            });

            _timers[receiver.Key] = timer;
            timer.Change(IntervalMs, IntervalMs);
        }
    }

    private void Stop(string key)
    {
        if (!_timers.TryGetValue(key, out var timer))
            return;

        _timers.Remove(key);
        timer.Dispose();
    }

    private static void Check(NvxBaseDevice receiver)
    {
        try
        {
            var control = receiver.Hardware?.Control;
            var receive = receiver.Hardware?.DmNaxRouting?.DmNaxReceive;

            if (control == null || receive == null)
                return;

            // Nothing has been sent to a receiver that was playing before the program started.
            var address = receive.MulticastAddress.StringValue;
            if (string.IsNullOrEmpty(address))
                address = receive.MulticastAddressFeedback.StringValue;

            if (!IsOnWrongAudio(control.AudioSource, control.ActiveAudioSourceFeedback, address))
                return;

            receiver.LogInformation("Playing the video stream's audio instead of the audio routed to it; sending the audio route again");
            receiver.SetSecondaryAudioAddress(address);
        }
        catch (Exception ex)
        {
            receiver.LogError("Unable to check audio: {message}", ex.Message);
            receiver.LogDebug(ex, "Stack trace: ");
        }
    }

    /// <summary>
    /// Whether a receiver told to play a NAX stream is playing the video stream's audio.
    /// </summary>
    /// <param name="commanded">The audio source last sent to the receiver.</param>
    /// <param name="active">The audio source it reports playing.</param>
    /// <param name="address">The NAX address routed to it.</param>
    private static bool IsOnWrongAudio(
        DmNvxControl.eAudioSource commanded,
        DmNvxControl.eAudioSource active,
        string address
    ) =>
        commanded == DmNvxControl.eAudioSource.DmNaxAudio
        && active == DmNvxControl.eAudioSource.PrimaryStreamAudio
        && !string.IsNullOrEmpty(address)
        && address != SecondaryAudioExtensions.NoRouteString;
}
