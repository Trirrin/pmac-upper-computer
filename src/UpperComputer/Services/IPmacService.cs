using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>PMAC controller communication interface.</summary>
    public interface IPmacService
    {
        bool IsConnected { get; }

        bool Connect();

        void Disconnect();

        string SendCommand(string command);

        /// <summary>
        /// Sends one on-line command and reports whether the controller accepted it.
        /// <paramref name="answer"/> carries the reply, or the reason the exchange failed.
        /// </summary>
        bool TrySendCommand(string command, out string answer);

        /// <summary>Reads an I/M/P variable.</summary>
        string ReadVariable(string variable);

        /// <summary>Polls controller status; unread fields are null.</summary>
        MachineStatus GetStatus();
    }
}
