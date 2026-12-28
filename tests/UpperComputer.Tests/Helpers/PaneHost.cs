using System;
using System.Drawing;
using System.Windows.Forms;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Helpers
{
    /// <summary>
    /// Shows a <see cref="PathPlanningPane"/> inside an off-screen transparent host form. The pane is a
    /// UserControl since the main window hosts it next to the shared canvas; tests that exercise it
    /// standalone still need a visible parent for layout, focus, and DrawToBitmap.
    /// </summary>
    internal sealed class PaneHost : IDisposable
    {
        public readonly Form Host;
        public readonly PathPlanningPane Pane;

        public PaneHost(PathPlanningPane pane)
        {
            Pane = pane;
            Host = new Form
            {
                Opacity = 0,
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-20000, -20000),
                ClientSize = new Size(1100, 680)
            };
            pane.Dock = DockStyle.Fill;
            Host.Controls.Add(pane);
            Host.Show();
        }

        public void Dispose()
        {
            Host.Dispose();
            if (!Pane.IsDisposed)
            {
                Pane.Dispose();
            }
        }
    }
}
