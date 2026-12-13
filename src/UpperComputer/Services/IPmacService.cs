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

        /// <summary>Reads an I/M/P variable.</summary>
        string ReadVariable(string variable);

        /// <summary>Polls controller status; unread fields are null.</summary>
        MachineStatus GetStatus();
    }
}
