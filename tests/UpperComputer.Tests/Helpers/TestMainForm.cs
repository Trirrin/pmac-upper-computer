using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using UpperComputer.Services;
using UpperComputer.Services.PathPlanning;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Helpers
{
    internal sealed class TestMainForm : MainForm
    {
        private readonly TempDirectory _settingsDirectory = new TempDirectory();

        public TestMainForm()
        {
            KeepMachineSettingsOutOfTheUserProfile();
        }

        public TestMainForm(IPmacService service)
            : base(service, NoOtherInstances)
        {
            KeepMachineSettingsOutOfTheUserProfile();
        }

        /// <summary>The workbench must neither read nor write the machine settings of whoever runs the tests.</summary>
        private void KeepMachineSettingsOutOfTheUserProfile()
        {
            MachineSettingsPath = _settingsDirectory.GetPath(MachineSettingsStore.FileName);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _settingsDirectory.Dispose();
            }
            base.Dispose(disposing);
        }

        /// <summary>Whether a copy of this program is running must not depend on the machine the tests run on.</summary>
        private static int[] NoOtherInstances()
        {
            return new int[0];
        }

        public void ClickToolbarButton(string text)
        {
            ToolStripItem item = FindToolbarButton(text);
            if (item != null)
            {
                item.PerformClick();
            }
        }

        public bool HasToolbarButton(string text)
        {
            return FindToolbarButton(text) != null;
        }

        public bool IsToolbarButtonChecked(string text)
        {
            ToolStripButton btn = FindToolbarButton(text) as ToolStripButton;
            return btn != null && btn.Checked;
        }

        public bool IsToolbarButtonEnabled(string text)
        {
            ToolStripItem item = FindToolbarButton(text);
            return item != null && item.Enabled;
        }

        public void ClickMenuItem(string text)
        {
            ToolStripMenuItem item = FindMenuItem(text);
            if (item != null)
            {
                item.PerformClick();
            }
        }

        public bool HasMenuItem(string text)
        {
            return FindMenuItem(text) != null;
        }

        public bool IsMenuItemChecked(string text)
        {
            ToolStripMenuItem item = FindMenuItem(text);
            return item != null && item.Checked;
        }

        public Button[] JogPad()
        {
            return new[] { JogButton(JogKey.Up), JogButton(JogKey.Left), JogButton(JogKey.Right), JogButton(JogKey.Down) };
        }

        /// <summary>The pad button of one direction; the Tag of each names its <see cref="JogKey"/>.</summary>
        public Button JogButton(JogKey key)
        {
            return FindDescendants<Button>(this).Single(b => key.ToString().Equals(b.Tag));
        }

        public NumericUpDown JogSpeedInput()
        {
            GroupBox pad = FindGroupBox(this, "点动");
            return pad.Controls.OfType<NumericUpDown>().Single();
        }

        // Raises the pad's mouse events through the designer-wired handlers, as a real press does.
        public void PressJogButton(JogKey key)
        {
            RaiseMouse(JogButton(key), "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, 5, 5, 0));
        }

        public void ReleaseJogButton(JogKey key)
        {
            RaiseMouse(JogButton(key), "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, 5, 5, 0));
        }

        public void DragOffJogButton(JogKey key)
        {
            RaiseMouse(JogButton(key), "OnMouseLeave", EventArgs.Empty);
        }

        /// <summary>Another window took the mouse capture from the button while it was held.</summary>
        public void LoseJogCapture(JogKey key)
        {
            RaiseMouse(JogButton(key), "OnMouseCaptureChanged", EventArgs.Empty);
        }

        public void LeaveJogSpeedInput()
        {
            RaiseMouse(JogSpeedInput(), "OnLeave", EventArgs.Empty);
        }

        private static void RaiseMouse(Control control, string method, EventArgs args)
        {
            typeof(Control).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(control, new object[] { args });
        }

        /// <summary>A button in the motion-control panel only: the planning pane's machine bar has a "停止" of its own.</summary>
        public Button FindMotionButton(string text)
        {
            GroupBox motion = FindGroupBox(this, "运动控制");
            return motion != null
                ? motion.Controls.OfType<Button>().FirstOrDefault(b => b.Text == text)
                : null;
        }

        public IList<ToolStripMenuItem> GetDropDownMenuItems(string topLevelText)
        {
            if (MainMenuStrip == null)
            {
                return new List<ToolStripMenuItem>();
            }
            ToolStripMenuItem top = MainMenuStrip.Items
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == topLevelText);
            if (top == null)
            {
                return new List<ToolStripMenuItem>();
            }
            return top.DropDownItems.OfType<ToolStripMenuItem>().ToList();
        }

        public bool HasTopLevelMenu(string text)
        {
            return MainMenuStrip != null
                && MainMenuStrip.Items.OfType<ToolStripMenuItem>().Any(item => item.Text == text);
        }

        public void SimulateCanvasClick()
        {
            MethodInfo onMouseClick = typeof(Control).GetMethod(
                "OnMouseClick", BindingFlags.Instance | BindingFlags.NonPublic);
            onMouseClick.Invoke(Canvas, new object[]
            {
                new MouseEventArgs(MouseButtons.Left, 1, 10, 10, 0)
            });
        }

        public TextBox FocusInputTextBox()
        {
            CoordinateInputPanel panel = FindDescendant<CoordinateInputPanel>(this);
            if (panel == null)
            {
                return null;
            }
            panel.FocusFirstBox();
            return panel.Controls.OfType<TextBox>().FirstOrDefault(t => t.Visible);
        }

        /// <summary>The control holding keyboard focus, through the nested page containers.</summary>
        public Control GetFocusedControl()
        {
            return FocusedControl ?? ActiveControl;
        }

        public bool SendCmdKey(Keys keyData)
        {
            Message msg = new Message();
            msg.HWnd = ActiveControl != null ? ActiveControl.Handle : Handle;
            msg.Msg = 0x0100; // WM_KEYDOWN
            msg.WParam = (IntPtr)(keyData & Keys.KeyCode);
            return ProcessCmdKey(ref msg, keyData);
        }

        public bool SendKeyDown(Keys keyData)
        {
            KeyEventArgs e = new KeyEventArgs(keyData);
            OnKeyDown(e);
            return e.Handled;
        }

        /// <summary>Runs one status-timer tick now, so the window is updated from what the controller answers at this moment.</summary>
        public void TickStatusTimer()
        {
            MethodInfo tick = typeof(MainForm).GetMethod("timer1_Tick", BindingFlags.Instance | BindingFlags.NonPublic);
            tick.Invoke(this, new object[] { null, EventArgs.Empty });
        }

        public Label FindStatusValueLabel(string title)
        {
            GroupBox statusGroup = FindGroupBox(this, "状态");
            if (statusGroup == null)
            {
                return null;
            }
            List<Label> labels = statusGroup.Controls.OfType<Label>().ToList();
            int titleIndex = labels.FindIndex(l => l.Text == title);
            if (titleIndex < 0 || titleIndex + 1 >= labels.Count)
            {
                return null;
            }
            return labels[titleIndex + 1];
        }

        private static GroupBox FindGroupBox(Control root, string text)
        {
            foreach (Control child in root.Controls)
            {
                GroupBox group = child as GroupBox;
                if (group != null && group.Text == text)
                {
                    return group;
                }
                GroupBox nested = FindGroupBox(child, text);
                if (nested != null)
                {
                    return nested;
                }
            }
            return null;
        }

        private ToolStripItem FindToolbarButton(string text)
        {
            foreach (ToolStrip ts in FindDescendants<ToolStrip>(this))
            {
                if (ts is MenuStrip || ts is StatusStrip)
                {
                    continue;
                }
                foreach (ToolStripItem item in ts.Items)
                {
                    if (item.Text == text)
                    {
                        return item;
                    }
                }
            }
            return null;
        }

        // The toolbar and the input panel sit inside the planning pane, out of reach of a plain Controls search.
        private static T FindDescendant<T>(Control root) where T : Control
        {
            foreach (T hit in FindDescendants<T>(root))
            {
                return hit;
            }
            return null;
        }

        private static IEnumerable<T> FindDescendants<T>(Control root) where T : Control
        {
            foreach (Control child in root.Controls)
            {
                if (child is T typed)
                {
                    yield return typed;
                }
                foreach (T nested in FindDescendants<T>(child))
                {
                    yield return nested;
                }
            }
        }

        private ToolStripMenuItem FindMenuItem(string text)
        {
            if (MainMenuStrip == null)
            {
                return null;
            }
            foreach (ToolStripMenuItem top in MainMenuStrip.Items.OfType<ToolStripMenuItem>())
            {
                foreach (ToolStripMenuItem sub in top.DropDownItems.OfType<ToolStripMenuItem>())
                {
                    if (sub.Text == text)
                    {
                        return sub;
                    }
                }
            }
            return null;
        }
    }
}
