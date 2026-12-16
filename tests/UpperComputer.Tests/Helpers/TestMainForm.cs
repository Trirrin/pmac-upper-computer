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
            CoordinateInputPanel panel = Controls.OfType<CoordinateInputPanel>().FirstOrDefault();
            if (panel == null)
            {
                return null;
            }
            panel.FocusFirstBox();
            return panel.Controls.OfType<TextBox>().FirstOrDefault(t => t.Visible);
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
            foreach (ToolStrip ts in Controls.OfType<ToolStrip>())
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
