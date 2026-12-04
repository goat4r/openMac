using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;

namespace Dzmac.Core
{
    internal sealed class TrafficHistory
    {
        internal const int Capacity = 120;
        private readonly double[] _receivedRates = new double[Capacity];
        private readonly double[] _sentRates = new double[Capacity];
        private int _next;
        private int _count;

        internal uint ReceivedBytes { get; private set; }
        internal uint SentBytes { get; private set; }
        internal long ReceivedDelta { get; private set; }
        internal long SentDelta { get; private set; }

        // TMAC skips the traffic event when GetIfEntry fails: no history is created or advanced.
        internal static void RecordReading(IDictionary<string, TrafficHistory> histories, string key,
            Func<(uint Received, uint Sent)> read)
        {
            (uint Received, uint Sent) counters;
            try
            {
                counters = read();
            }
            catch (NetworkInformationException)
            {
                return;
            }

            if (!histories.TryGetValue(key, out var history))
            {
                history = new TrafficHistory();
                histories.Add(key, history);
            }
            history.Record(counters.Received, counters.Sent);
        }

        internal void Record(uint received, uint sent)
        {
            ReceivedDelta = TrafficDisplay.IntervalBytes(received, ReceivedBytes);
            SentDelta = TrafficDisplay.IntervalBytes(sent, SentBytes);
            ReceivedBytes = received;
            SentBytes = sent;
            _receivedRates[_next] = TrafficDisplay.PlotRate(ReceivedDelta * 8);
            _sentRates[_next] = TrafficDisplay.PlotRate(SentDelta * 8);
            _next = (_next + 1) % Capacity;
            _count = Math.Min(_count + 1, Capacity);
        }

        internal double CopyPlot(double[] received, double[] sent)
        {
            var padding = Capacity - _count;
            Array.Clear(received, 0, padding);
            Array.Clear(sent, 0, padding);
            var maximum = 1d;
            var index = (_next + padding) % Capacity;
            for (var i = padding; i < Capacity; i++)
            {
                received[i] = _receivedRates[index];
                sent[i] = _sentRates[index];
                maximum = Math.Max(maximum, Math.Max(received[i], sent[i]));
                index = (index + 1) % Capacity;
            }
            return maximum;
        }
    }
}
