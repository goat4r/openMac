using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using Dzmac.Core;

namespace Dzmac.Tests
{
    [TestClass]
    public class TrafficHistoryTests
    {
        [TestMethod]
        public void NewHistoryStartsBlankAndTracksEachDirectionsCountersIndependently()
        {
            var history = new TrafficHistory();
            var received = Enumerable.Repeat(99d, TrafficHistory.Capacity).ToArray();
            var sent = (double[])received.Clone();
            Assert.AreEqual(1d, history.CopyPlot(received, sent));
            Assert.IsTrue(received.All(value => value == 0) && sent.All(value => value == 0));
            history.Record(100, 500);
            history.Record(101, 504);
            Assert.AreEqual(1L, history.ReceivedDelta);
            Assert.AreEqual(4L, history.SentDelta);
            Assert.AreEqual(32d, history.CopyPlot(received, sent));
            Assert.IsTrue(received.All(value => value == 0));
            Assert.AreEqual(32d, sent.Last());
            history.Record(51, 510);
            Assert.AreEqual(0L, history.ReceivedDelta);
            Assert.AreEqual(6L, history.SentDelta);
        }

        [TestMethod]
        public void BackgroundSamplesMoveOneSlotPerTickAndExpireAfter120Slots()
        {
            var first = new TrafficHistory();
            var second = new TrafficHistory();
            var received = new double[TrafficHistory.Capacity];
            var sent = new double[TrafficHistory.Capacity];
            first.Record(10, 11);
            second.Record(100, 101);
            first.Record(21, 25);
            second.Record(103, 108);
            for (int i = 0; i < 55; ++i)
            {
                first.Record(21, 25);
                second.Record(103, 108);
            }
            first.CopyPlot(received, sent);
            Assert.AreEqual(88d, received[119 - 55]);
            Assert.AreEqual(112d, sent[119 - 55]);
            second.CopyPlot(received, sent);
            Assert.AreEqual(24d, received[119 - 55]);
            Assert.AreEqual(56d, sent[119 - 55]);
            for (int i = 55; i < 120; ++i)
                first.Record(21, 25);
            Assert.AreEqual(1d, first.CopyPlot(received, sent));
            Assert.IsTrue(received.All(value => value == 0) && sent.All(value => value == 0));
        }

        [TestMethod]
        public void FailedCounterReadSkipsTheTickAndKeepsThePreviousReadout()
        {
            var histories = new Dictionary<string, TrafficHistory>();
            (uint, uint) Fail() => throw new NetworkInformationException(1168);

            TrafficHistory.RecordReading(histories, "a", Fail);
            Assert.AreEqual(0, histories.Count, "a failed first read creates no history");

            TrafficHistory.RecordReading(histories, "a", () => (100u, 500u));
            TrafficHistory.RecordReading(histories, "a", () => (110u, 520u));
            var history = histories["a"];
            var received = new double[TrafficHistory.Capacity];
            var sent = new double[TrafficHistory.Capacity];
            var maximum = history.CopyPlot(received, sent);

            TrafficHistory.RecordReading(histories, "a", Fail);
            Assert.AreSame(history, histories["a"], "a failed read keeps the existing history");
            Assert.AreEqual(110u, history.ReceivedBytes);
            Assert.AreEqual(520u, history.SentBytes);
            Assert.AreEqual(10L, history.ReceivedDelta);
            Assert.AreEqual(20L, history.SentDelta);
            var receivedAfter = new double[TrafficHistory.Capacity];
            var sentAfter = new double[TrafficHistory.Capacity];
            Assert.AreEqual(maximum, history.CopyPlot(receivedAfter, sentAfter));
            CollectionAssert.AreEqual(received, receivedAfter, "the chart does not advance on a skipped tick");
            CollectionAssert.AreEqual(sent, sentAfter);

            TrafficHistory.RecordReading(histories, "a", () => (115u, 530u));
            Assert.AreEqual(5L, history.ReceivedDelta);
            Assert.AreEqual(10L, history.SentDelta);
            history.CopyPlot(receivedAfter, sentAfter);
            Assert.AreEqual(received[TrafficHistory.Capacity - 1], receivedAfter[TrafficHistory.Capacity - 2]);
        }
    }
}
