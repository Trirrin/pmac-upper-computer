using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Services;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Tests.Helpers;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class MainFormRotaryBufferTests
    {
        // A failed assertion must not leave the port closed to questions for the tests that follow.
        [TestCleanup]
        public void LeaveNoRotaryBufferOpenForTheOtherTests()
        {
            PmacRotaryBuffer.Discard(new FakePmacService { IsConnected = true }, 1);
        }

        [TestMethod]
        public void WhileARotaryBufferIsOpen_TheStatusPollReadsNothingButThePositionRegisters_UntilTheBufferIsClosed()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 12, 34);
            FakePmacController controller = new FakePmacController(service);
            PmacRotaryBuffer buffer = new PmacRotaryBuffer(service, 1, 400);
            using (TestMainForm form = new TestMainForm(service))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                form.ClickToolbarButton("连接");

                Label posLabel = form.FindStatusValueLabel("当前坐标");
                Label homeLabel = form.FindStatusValueLabel("回零状态");
                form.TickStatusTimer();
                Assert.AreEqual("X=12.00  Y=34.00", posLabel.Text);
                Assert.AreEqual("已回零", homeLabel.Text);

                // A streamed run has its buffer open from before the first poll until its last line is sent.
                Assert.IsNull(buffer.Define());
                Assert.IsNull(buffer.Open());
                service.ReadQueries.Clear();
                service.SentCommands.Clear();
                form.TickStatusTimer();
                Assert.IsEmpty(service.ReadQueries, "The variable reads would be refused or kept as lines of the program.");
                CollectionAssert.AreEqual(new[] { "RHL:$00008B,1", "RHL:$00010B,1" }, service.SentCommands);
                Assert.AreEqual("X=12.00  Y=34.00", posLabel.Text);
                Assert.AreEqual("N/A", homeLabel.Text);

                // The position follows the registers while the buffer is open.
                FakeStage.SetPosition(service, 71, 69.82);
                form.TickStatusTimer();
                Assert.AreEqual("X=71.00  Y=69.82", posLabel.Text);

                Assert.IsNull(buffer.Close());
                form.TickStatusTimer();
                Assert.AreEqual("X=71.00  Y=69.82", posLabel.Text);
                Assert.AreEqual("已回零", homeLabel.Text);
                Assert.IsNull(buffer.Delete());
                Assert.AreEqual(0, controller.RotaryWords(1));
            }
        }

        [TestMethod]
        public void AfterADisconnectWithABufferOpen_TheStatusPollAsksForNothingButThePositionRegisters_UntilACloseIsAnswered()
        {
            FakePmacService service = new FakePmacService();
            FakeStage.SetStage(service, 12, 34);
            new FakePmacController(service);
            PmacRotaryBuffer buffer = new PmacRotaryBuffer(service, 1, 400);
            using (TestMainForm form = new TestMainForm(service))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                form.ClickToolbarButton("连接");
                Assert.IsNull(buffer.Define());
                Assert.IsNull(buffer.Open());

                // Whether the controller closed the buffer when the connection dropped is not known.
                service.ReadQueries.Clear();
                form.ClickToolbarButton("断开");
                form.ClickToolbarButton("连接");
                form.TickStatusTimer();

                Assert.IsTrue(PmacRotaryBuffer.IsOpenOnPort);
                Assert.IsEmpty(service.ReadQueries);
                Assert.AreEqual("X=12.00  Y=34.00", form.FindStatusValueLabel("当前坐标").Text);
                Assert.AreEqual("N/A", form.FindStatusValueLabel("回零状态").Text);

                Assert.IsNull(buffer.Close());
                form.TickStatusTimer();
                Assert.AreEqual("已回零", form.FindStatusValueLabel("回零状态").Text);
            }
        }
    }
}
