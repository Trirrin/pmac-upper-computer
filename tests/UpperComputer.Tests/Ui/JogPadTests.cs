using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    /// <summary>The jog pad of the main window: hold a button to move its axis, release it to stop.</summary>
    [STATestClass]
    public class JogPadTests
    {
        /// <summary>
        /// The window shown, with the command log cleared of what showing it sent: the planning pane
        /// reads the controller's rotary buffer state when it comes up while connected.
        /// </summary>
        private static TestMainForm ShowWindow(FakePmacService pmac)
        {
            TestMainForm main = new TestMainForm(pmac);
            main.ShowInTaskbar = false;
            main.Opacity = 0;
            main.Show();
            pmac.SentCommands.Clear();
            return main;
        }

        private static string Sent(FakePmacService pmac)
        {
            return "Sent: [" + string.Join(" | ", pmac.SentCommands) + "]";
        }

        private static void Deactivate(Form form)
        {
            MethodInfo m = typeof(Form).GetMethod("OnDeactivate", BindingFlags.Instance | BindingFlags.NonPublic);
            m.Invoke(form, new object[] { EventArgs.Empty });
        }

        [TestMethod]
        public void Pad_WorksOnlyWhileConnected()
        {
            FakePmacService pmac = new FakePmacService { ConnectResult = true };
            using (TestMainForm main = new TestMainForm(pmac))
            {
                main.ShowInTaskbar = false;
                main.Opacity = 0;
                main.Show();
                Button[] pad = main.JogPad();
                Assert.HasCount(4, pad);
                foreach (Button b in pad)
                {
                    Assert.IsFalse(b.Enabled, b.Text);
                }
                Assert.IsFalse(main.JogSpeedInput().Enabled);

                main.ClickToolbarButton("连接");
                foreach (Button b in pad)
                {
                    Assert.IsTrue(b.Enabled, b.Text);
                }
                Assert.IsTrue(main.JogSpeedInput().Enabled);

                main.ClickToolbarButton("断开");
                foreach (Button b in pad)
                {
                    Assert.IsFalse(b.Enabled, b.Text);
                }
            }
        }

        [TestMethod]
        public void Pad_ButtonsLieWhereTheAxesMove()
        {
            using (TestMainForm main = ShowWindow(new FakePmacService { IsConnected = true }))
            {
                Button up = main.JogButton(JogKey.Up);
                Button down = main.JogButton(JogKey.Down);
                Button left = main.JogButton(JogKey.Left);
                Button right = main.JogButton(JogKey.Right);

                Assert.IsTrue(up.Top < left.Top && up.Top < right.Top, "Y- is the top row");
                Assert.IsTrue(down.Top > left.Top && down.Top > right.Top, "Y+ is the bottom row");
                Assert.IsTrue(left.Left < up.Left && left.Left < down.Left, "X- is on the left");
                Assert.IsTrue(right.Left > up.Left && right.Left > down.Left, "X+ is on the right");
                Assert.IsTrue(up.Left < right.Left && up.Right > left.Left, "the Y buttons sit between the X ones");

                // #1+ moves right and #2+ moves down on this stage, so the button on top is Y-.
                StringAssert.Contains(up.Text, "Y-");
                StringAssert.Contains(down.Text, "Y+");
                StringAssert.Contains(left.Text, "X-");
                StringAssert.Contains(right.Text, "X+");
            }
        }

        [TestMethod]
        public void Pad_HoldingMovesTheAxis_ReleasingStopsIt_AndAHeldButtonIsNotRepeated()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            using (TestMainForm main = ShowWindow(pmac))
            {
                main.PressJogButton(JogKey.Right);
                main.PressJogButton(JogKey.Right);
                main.PressJogButton(JogKey.Up);

                // Right is #1J+, the top button is #2J- because #2+ moves downwards.
                CollectionAssert.AreEqual(new[] { "I122=10", "#1J+", "I222=10", "#2J-" }, pmac.SentCommands, Sent(pmac));

                main.ReleaseJogButton(JogKey.Right);
                main.ReleaseJogButton(JogKey.Up);
                CollectionAssert.AreEqual(new[] { "I122=10", "#1J+", "I222=10", "#2J-", "#1J/", "#2J/" }, pmac.SentCommands, Sent(pmac));

                pmac.SentCommands.Clear();
                main.PressJogButton(JogKey.Left);
                main.PressJogButton(JogKey.Down);
                main.ReleaseJogButton(JogKey.Left);
                main.ReleaseJogButton(JogKey.Down);
                CollectionAssert.AreEqual(new[] { "#1J-", "#2J+", "#1J/", "#2J/" }, pmac.SentCommands, Sent(pmac));
            }
        }

        [TestMethod]
        public void Pad_AReleaseThatNeverArrives_StopsTheAxisAnyway()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            using (TestMainForm main = ShowWindow(pmac))
            {
                // Dragged off the button while holding it.
                main.PressJogButton(JogKey.Right);
                main.DragOffJogButton(JogKey.Right);
                CollectionAssert.AreEqual(new[] { "I122=10", "#1J+", "#1J/" }, pmac.SentCommands, Sent(pmac));

                // Another window took the mouse capture.
                pmac.SentCommands.Clear();
                main.PressJogButton(JogKey.Left);
                main.LoseJogCapture(JogKey.Left);
                CollectionAssert.AreEqual(new[] { "#1J-", "#1J/" }, pmac.SentCommands, Sent(pmac));

                // The main window itself lost focus while the button was held.
                pmac.SentCommands.Clear();
                main.PressJogButton(JogKey.Up);
                Deactivate(main);
                CollectionAssert.AreEqual(new[] { "I222=10", "#2J-", "#2J/" }, pmac.SentCommands, Sent(pmac));
            }
        }

        [TestMethod]
        public void Pad_TakesTheNewSpeedOnceTheBoxIsLeft()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            using (TestMainForm main = ShowWindow(pmac))
            {
                main.JogSpeedInput().Value = 25m;
                main.LeaveJogSpeedInput();

                main.PressJogButton(JogKey.Right);
                main.ReleaseJogButton(JogKey.Right);
                CollectionAssert.AreEqual(new[] { "I122=25", "#1J+", "#1J/" }, pmac.SentCommands, Sent(pmac));
            }
        }

        [TestMethod]
        public void Pad_DisconnectingWhileAnAxisMoves_StopsItFirst()
        {
            // The link is made through the toolbar, which is what enables 断开.
            FakePmacService pmac = new FakePmacService { ConnectResult = true };
            using (TestMainForm main = ShowWindow(pmac))
            {
                main.ClickToolbarButton("连接");
                pmac.SentCommands.Clear();
                main.PressJogButton(JogKey.Right);

                main.ClickToolbarButton("断开");

                Assert.IsFalse(pmac.IsConnected);
                CollectionAssert.AreEqual(new[] { "I122=10", "#1J+", "#1J/" }, pmac.SentCommands, Sent(pmac));
                foreach (Button b in main.JogPad())
                {
                    Assert.IsFalse(b.Enabled, b.Text);
                }
            }
        }

        [TestMethod]
        public void Pad_StaysDisabledWhileAHomingCycleRuns()
        {
            // Only the PLC writes P3000; 1 is a cycle in progress.
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            pmac.VariableResponses["P3000"] = "1";
            using (TestMainForm main = ShowWindow(pmac))
            {
                foreach (Button b in main.JogPad())
                {
                    Assert.IsFalse(b.Enabled, b.Text);
                }

                pmac.SentCommands.Clear();
                main.PressJogButton(JogKey.Right);
                Assert.IsEmpty(pmac.SentCommands, "A jog would cut into the homing moves on the same motor.");

                pmac.VariableResponses["P3000"] = "0";
                main.TickStatusTimer();
                foreach (Button b in main.JogPad())
                {
                    Assert.IsTrue(b.Enabled, b.Text);
                }
            }
        }

        [TestMethod]
        public void Pad_ARefusedCommand_IsReportedOnTheCanvasNotice()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            // The controller refuses the jog itself; the speed before it is taken.
            pmac.CommandHandler = command => command == "#1J+" ? "\aERR003\r\n" : string.Empty;
            using (TestMainForm main = ShowWindow(pmac))
            {
                main.PressJogButton(JogKey.Right);
                main.ReleaseJogButton(JogKey.Right);

                // The controller's refusal (<BEL>ERR003) is what the notice shows, without its control
                // characters.
                StringAssert.Contains(main.Canvas.Notice, "ERR003");
                Assert.IsFalse(main.Canvas.Notice.Contains("\a") || main.Canvas.Notice.Contains("\r"));
            }
        }
    }
}
