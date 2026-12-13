using System.Windows.Forms;
using UpperComputer.Ui;

namespace UpperComputer.Tests.Helpers
{
    internal sealed class TestCanvas : CanvasPanel
    {
        public void PressLeft(int x, int y)
        {
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
        }

        public void ReleaseLeft(int x, int y)
        {
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
        }

        public void PressRight(int x, int y)
        {
            OnMouseDown(new MouseEventArgs(MouseButtons.Right, 1, x, y, 0));
        }

        public void PressMove(int x, int y)
        {
            OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, x, y, 0));
        }
    }
}
