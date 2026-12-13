using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using FlightRecorder.Client.Logics;
using System.Threading.Tasks;

namespace FlightRecorder.Client.ViewModels.Tests
{
    [TestClass]
    public class RemoteDialogLogicTests
    {
        [TestMethod]
        public async Task QuestionGoesToThePanelInsteadOfADialog()
        {
            var inner = new Mock<IDialogLogic>(MockBehavior.Strict);
            var logic = new RemoteDialogLogic(inner.Object);
            var call = new RemoteCall();

            var answer = await RemoteDialogLogic.RunAsync(call, async () =>
            {
                await Task.Yield();
                return logic.Confirm("Sure?");
            });

            Assert.IsFalse(answer);
            Assert.AreEqual("Sure?", call.Confirmation);
        }

        [TestMethod]
        public async Task ConfirmedCallAnswersYesAndErrorsAreReturned()
        {
            var inner = new Mock<IDialogLogic>(MockBehavior.Strict);
            var logic = new RemoteDialogLogic(inner.Object);
            var call = new RemoteCall { Confirmed = true };

            var answer = await RemoteDialogLogic.RunAsync(call, () =>
            {
                logic.Error("Broken");
                return Task.FromResult(logic.Confirm("Sure?"));
            });

            Assert.IsTrue(answer);
            Assert.AreEqual("Broken", call.Error);
        }

        [TestMethod]
        public async Task DesktopDialogsAreBackAfterTheCall()
        {
            var inner = new Mock<IDialogLogic>();
            inner.Setup(o => o.Confirm("Sure?")).Returns(true);
            var logic = new RemoteDialogLogic(inner.Object);

            await RemoteDialogLogic.RunAsync(new RemoteCall(), () => Task.FromResult(true));

            Assert.IsTrue(logic.Confirm("Sure?"));
        }
    }
}
