using FlightRecorder.Client.Logics;
using FlightRecorder.Client.SimConnectMSFS;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using static FlightRecorder.Client.StateMachine;

namespace FlightRecorder.Client.ViewModels.Tests
{
    [TestClass]
    public class PanelTransportTests
    {
        private State state;
        private List<Event> events = null!;
        private Mock<IReplayLogic> replay = null!;
        private MainViewModel viewModel = null!;
        private PanelTransport transport = null!;

        [TestInitialize]
        public void Setup()
        {
            events = new();
            var stateMachine = new Mock<IStateMachine>();
            stateMachine.Setup(o => o.CurrentState).Returns(() => state);
            stateMachine.Setup(o => o.TransitAsync(It.IsAny<Event>(), It.IsAny<bool>())).Returns((Event e, bool _) =>
            {
                events.Add(e);
                if (e == Event.Pause) state = State.PausingSaved;
                if (e == Event.Resume || e == Event.Replay) state = State.ReplayingSaved;
                return Task.FromResult(true);
            });

            // One frame every 100 ms for 100 s.
            replay = new Mock<IReplayLogic>();
            replay.Setup(o => o.Records).Returns(Enumerable.Range(0, 1001).Select(i => (5000L + i * 100, new AircraftPositionStruct())).ToList());

            viewModel = new MainViewModel(NullLogger<MainViewModel>.Instance, Mock.Of<IThreadLogic>(), Mock.Of<IRecorderLogic>(), replay.Object, Mock.Of<IConnector>());
            transport = new PanelTransport(stateMachine.Object, replay.Object, viewModel);
            state = State.ReplayingSaved;
        }

        [TestMethod]
        public async Task SkippingDuringAReplayPausesMovesAndResumes()
        {
            await transport.SkipAsync(10);

            Assert.AreEqual(100, viewModel.CurrentFrame);
            replay.Verify(o => o.Seek(100));
            CollectionAssert.AreEqual(new[] { Event.Pause, Event.Resume }, events);
        }

        [TestMethod]
        public async Task SkippingWhilePausedStaysPaused()
        {
            state = State.PausingSaved;

            await transport.SeekAsync(0.5);

            Assert.AreEqual(500, viewModel.CurrentFrame);
            Assert.AreEqual(0, events.Count);
        }

        [TestMethod]
        public async Task DraggingTheTimelineResumesOnlyOnRelease()
        {
            await transport.StartScrubAsync();
            await transport.SeekAsync(0.2);
            await transport.SeekAsync(0.7);
            CollectionAssert.AreEqual(new[] { Event.Pause }, events);

            await transport.EndScrubAsync();

            Assert.AreEqual(700, viewModel.CurrentFrame);
            CollectionAssert.AreEqual(new[] { Event.Pause, Event.Resume }, events);
        }

        [TestMethod]
        public async Task WindingGetsFasterAndPlayResumes()
        {
            await transport.ShuttleAsync(1);
            await transport.ShuttleAsync(1);
            Assert.AreEqual(4, transport.ShuttleSpeed);

            transport.Advance(TimeSpan.FromSeconds(1));
            Assert.AreEqual(40, viewModel.CurrentFrame);

            await transport.ShuttleAsync(-1);
            Assert.AreEqual(-2, transport.ShuttleSpeed);

            await transport.PlayAsync();
            Assert.AreEqual(0, transport.ShuttleSpeed);
            Assert.AreEqual(State.ReplayingSaved, state);
        }

        [TestMethod]
        public async Task RewindStopsAtTheStartAndStaysPaused()
        {
            viewModel.CurrentFrame = 10;
            await transport.ShuttleAsync(-1);

            transport.Advance(TimeSpan.FromSeconds(5));

            Assert.AreEqual(0, viewModel.CurrentFrame);
            Assert.AreEqual(0, transport.ShuttleSpeed);
            Assert.AreEqual(State.PausingSaved, state);
        }

        [TestMethod]
        public async Task NothingMovesWhileRecording()
        {
            state = State.Recording;

            Assert.IsFalse(await transport.ShuttleAsync(1));
            Assert.IsFalse(await transport.SkipAsync(10));
            replay.Verify(o => o.Seek(It.IsAny<int>()), Times.Never);
        }
    }
}
