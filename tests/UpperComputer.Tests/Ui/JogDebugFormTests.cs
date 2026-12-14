using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UpperComputer.Models;
using UpperComputer.Services;
using UpperComputer.Tests.Helpers;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Ui
{
    [STATestClass]
    public class JogDebugFormTests
    {
        internal static void TriggerActivated(Form form)
        {
            MethodInfo m = typeof(Form).GetMethod("OnActivated", BindingFlags.Instance | BindingFlags.NonPublic);
            m.Invoke(form, new object[] { EventArgs.Empty });
        }

        private static void TriggerDeactivate(Form form)
        {
            MethodInfo m = typeof(Form).GetMethod("OnDeactivate", BindingFlags.Instance | BindingFlags.NonPublic);
            m.Invoke(form, new object[] { EventArgs.Empty });
        }

        internal static bool SendCmdKey(Form form, Keys keyData)
        {
            MethodInfo m = typeof(Control).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic);
            Message msg = new Message
            {
                HWnd = form.ActiveControl != null ? form.ActiveControl.Handle : form.Handle,
                Msg = 0x0100, // WM_KEYDOWN
                WParam = (IntPtr)(keyData & Keys.KeyCode)
            };
            object[] args = { msg, keyData };
            return (bool)m.Invoke(form, args);
        }

        private static void SendKeyUp(Form form, Keys keyData)
        {
            MethodInfo m = typeof(Control).GetMethod("OnKeyUp", BindingFlags.Instance | BindingFlags.NonPublic);
            m.Invoke(form, new object[] { new KeyEventArgs(keyData) });
        }

        [TestMethod]
        public void StageMapControl_ProjectsBoundsWithUniformScaleAndYDown()
        {
            StageBounds soft = StageBounds.DefaultSoftLimits;
            StageBounds hard = StageBounds.MeasuredHardLimits;
            StageMapLayout layout = StageMapControl.ComputeLayout(new Size(520, 320), soft, hard);

            Assert.IsTrue(layout.SoftRect.Width > 0);
            Assert.IsTrue(layout.SoftRect.Height > 0);

            double scaleX = layout.SoftRect.Width / soft.WidthMm;
            double scaleY = layout.SoftRect.Height / soft.HeightMm;
            Assert.AreEqual(scaleX, scaleY, 1e-3);

            // +Y points down on this stage: YMin at top, YMax at bottom.
            PointF tl = layout.MachineToPixel(soft.XMinMm, soft.YMinMm);
            PointF br = layout.MachineToPixel(soft.XMaxMm, soft.YMaxMm);
            Assert.AreEqual(layout.SoftRect.Left, tl.X, 0.5f);
            Assert.AreEqual(layout.SoftRect.Top, tl.Y, 0.5f);
            Assert.AreEqual(layout.SoftRect.Right, br.X, 0.5f);
            Assert.AreEqual(layout.SoftRect.Bottom, br.Y, 0.5f);

            PointF origin = layout.MachineToPixel(0, 0);
            PointF rightDown = layout.MachineToPixel(50, 50);
            Assert.IsTrue(rightDown.X > origin.X);
            Assert.IsTrue(rightDown.Y > origin.Y);
        }

        [TestMethod]
        public void StageMapControl_RendersDisconnectedInsideAndOutOfBoundsWithoutError()
        {
            using (StageMapControl map = new StageMapControl { Size = new Size(520, 320) })
            using (Bitmap bmp = new Bitmap(520, 320))
            {
                map.DrawToBitmap(bmp, new Rectangle(0, 0, 520, 320));

                map.SetPosition(35.2, 42.8);
                map.KeyboardActive = true;
                map.ActiveX = JogDirection.Positive;
                map.DrawToBitmap(bmp, new Rectangle(0, 0, 520, 320));

                map.SetPosition(270.0, 170.0);
                map.DrawToBitmap(bmp, new Rectangle(0, 0, 520, 320));

                Assert.IsFalse(map.SoftLimits.Contains(270.0, 170.0));
            }
        }

        [TestMethod]
        public void JogDebugForm_InactiveWindow_IgnoresArrowKeys()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            using (JogDebugForm form = new JogDebugForm(pmac))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                TriggerDeactivate(form);

                Assert.IsFalse(SendCmdKey(form, Keys.Right));
                SendKeyUp(form, Keys.Right);

                Assert.IsEmpty(pmac.SentCommands);
            }
        }

        [TestMethod]
        public void JogDebugForm_ActiveWindow_JogsOnPressStopsOnReleaseAndDeduplicatesRepeat()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            using (JogDebugForm form = new JogDebugForm(pmac))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                TriggerActivated(form);
                form.StageMap.Focus();

                Assert.IsTrue(SendCmdKey(form, Keys.Right));
                Assert.IsTrue(SendCmdKey(form, Keys.Right));
                Assert.IsTrue(SendCmdKey(form, Keys.Up));
                SendKeyUp(form, Keys.Right);
                SendKeyUp(form, Keys.Up);

                CollectionAssert.AreEqual(
                    new[] { "I122=10", "#1J+", "I222=10", "#2J-", "#1J/", "#2J/" },
                    pmac.SentCommands);
            }
        }

        [TestMethod]
        public void JogDebugForm_DeactivateWhileJogging_StopsActiveAxesImmediately()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            using (JogDebugForm form = new JogDebugForm(pmac))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                TriggerActivated(form);
                form.StageMap.Focus();

                SendCmdKey(form, Keys.Right);
                SendCmdKey(form, Keys.Down);
                TriggerDeactivate(form);

                CollectionAssert.AreEqual(
                    new[] { "I122=10", "#1J+", "I222=10", "#2J+", "#1J/", "#2J/" },
                    pmac.SentCommands);
                Assert.IsFalse(form.IsJogMoving);
            }
        }

        [TestMethod]
        public void JogDebugForm_SpeedInputFocused_YieldsArrowsAndEnterAppliesSpeed()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            using (JogDebugForm form = new JogDebugForm(pmac))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                TriggerActivated(form);

                form.SpeedInput.Focus();
                Assert.IsFalse(SendCmdKey(form, Keys.Up));
                Assert.IsFalse(SendCmdKey(form, Keys.Right));
                Assert.IsEmpty(pmac.SentCommands);

                form.SpeedInput.Value = 25m;
                Assert.IsTrue(SendCmdKey(form, Keys.Enter));
                Assert.IsTrue(form.IsKeyboardJogArmed);

                Assert.IsTrue(SendCmdKey(form, Keys.Right));
                SendKeyUp(form, Keys.Right);

                CollectionAssert.AreEqual(
                    new[] { "I122=25", "#1J+", "#1J/" },
                    pmac.SentCommands);
            }
        }

        [TestMethod]
        public void JogDebugForm_EscapeKey_ForceStopsBothAxes()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            using (JogDebugForm form = new JogDebugForm(pmac))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                TriggerActivated(form);

                Assert.IsTrue(form.StopButton.Left >= 0);
                Assert.IsTrue(form.StopButton.Right <= form.StopButton.Parent.ClientSize.Width);

                Assert.IsTrue(SendCmdKey(form, Keys.Escape));
                CollectionAssert.AreEqual(new[] { "#1J/", "#2J/" }, pmac.SentCommands);
            }
        }

        [TestMethod]
        public void JogDebugForm_ClosingWhileJogging_StopsActiveAxis()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            using (JogDebugForm form = new JogDebugForm(pmac))
            {
                form.ShowInTaskbar = false;
                form.Opacity = 0;
                form.Show();
                TriggerActivated(form);
                form.StageMap.Focus();

                SendCmdKey(form, Keys.Up);
                form.Close();

                CollectionAssert.AreEqual(
                    new[] { "I222=10", "#2J-", "#2J/" },
                    pmac.SentCommands);
            }
        }

        [TestMethod]
        public void JogDebugForm_LoadsControllerLimitsAndPollsPositionAndRefreshesLimitsDynamically()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = true };
            pmac.VariableResponses["I113 I114 I213 I214"] = "240000 -100000 150000 -40000";
            pmac.VariableResponses["#1P #2P"] = "50000 25000";

            using (JogDebugForm form = new JogDebugForm(pmac))
            {
                form.PollPositionNow();

                Assert.IsTrue(form.StageMap.SoftLimits.FromController);
                Assert.AreEqual(-100.0, form.StageMap.SoftLimits.XMinMm, 1e-6);
                Assert.AreEqual(240.0, form.StageMap.SoftLimits.XMaxMm, 1e-6);
                Assert.AreEqual(-40.0, form.StageMap.SoftLimits.YMinMm, 1e-6);
                Assert.AreEqual(150.0, form.StageMap.SoftLimits.YMaxMm, 1e-6);
                Assert.AreEqual(50.0, form.StageMap.PosXMm.Value, 1e-6);
                Assert.AreEqual(25.0, form.StageMap.PosYMm.Value, 1e-6);

                pmac.VariableResponses["I113 I114 I213 I214"] = "260000 -118000 160000 -49000";
                for (int i = 0; i < JogDebugForm.LimitsRefreshPollInterval; i++)
                {
                    form.PollPositionNow();
                }

                Assert.AreEqual(-118.0, form.StageMap.SoftLimits.XMinMm, 1e-6);
                Assert.AreEqual(260.0, form.StageMap.SoftLimits.XMaxMm, 1e-6);
                Assert.AreEqual(-49.0, form.StageMap.SoftLimits.YMinMm, 1e-6);
                Assert.AreEqual(160.0, form.StageMap.SoftLimits.YMaxMm, 1e-6);
            }
        }

        [TestMethod]
        public void MainForm_DebugMenu_OpensSingleInstanceAndStopsJogBeforeDisconnect()
        {
            FakePmacService pmac = new FakePmacService { IsConnected = false, ConnectResult = true };
            using (TestMainForm main = new TestMainForm(pmac))
            {
                main.ShowInTaskbar = false;
                main.Opacity = 0;
                main.Show();

                Assert.IsTrue(main.HasTopLevelMenu("调试"));
                Assert.IsTrue(main.HasMenuItem("手动点动调试…"));

                main.ClickToolbarButton("连接");
                Assert.IsTrue(pmac.IsConnected);

                main.Canvas.Focus();
                double beforeOriginX = main.Canvas.Mapper.Config.OriginX;
                main.SendKeyDown(Keys.Left);
                Assert.AreNotEqual(beforeOriginX, main.Canvas.Mapper.Config.OriginX);
                Assert.IsEmpty(pmac.SentCommands);

                main.ClickMenuItem("手动点动调试…");
                JogDebugForm first = main.ActiveJogDebugForm;
                Assert.IsNotNull(first);
                Assert.IsTrue(first.Visible);

                main.ClickMenuItem("手动点动调试…");
                Assert.AreSame(first, main.ActiveJogDebugForm);

                TriggerActivated(first);
                first.StageMap.Focus();
                Assert.IsTrue(SendCmdKey(first, Keys.Right));
                CollectionAssert.AreEqual(new[] { "I122=10", "#1J+" }, pmac.SentCommands);

                main.ClickToolbarButton("断开");
                Assert.IsFalse(pmac.IsConnected);
                CollectionAssert.AreEqual(new[] { "I122=10", "#1J+", "#1J/" }, pmac.SentCommands);
            }
        }
    }
}
