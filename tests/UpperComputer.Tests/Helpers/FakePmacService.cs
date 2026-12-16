using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Services;

namespace UpperComputer.Tests.Helpers
{
    internal sealed class FakePmacService : IPmacService
    {
        public bool IsConnected { get; set; }

        public bool ConnectResult { get; set; } = true;

        public List<string> SentCommands { get; } = new List<string>();

        public List<string> ReadQueries { get; } = new List<string>();

        public Dictionary<string, string> VariableResponses { get; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public Func<string, string> CommandHandler { get; set; }

        /// <summary>Commands the controller refuses, answered the way PMAC reports a command error with I6=1.</summary>
        public HashSet<string> RejectedCommands { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// A reply longer than this does not come back whole from the controller. TrySendCommand then
        /// reports a cut transmission the way PcommServer does without COMM_EOT: false, no answer.
        /// </summary>
        public int MaxReplyCharacters { get; set; } = int.MaxValue;

        public bool Connect()
        {
            IsConnected = ConnectResult;
            return IsConnected;
        }

        public void Disconnect()
        {
            IsConnected = false;
        }

        public string SendCommand(string command)
        {
            if (!IsConnected)
            {
                return "ERR: 未连接";
            }
            SentCommands.Add(command);
            if (CommandHandler != null)
            {
                return CommandHandler(command);
            }
            return string.Empty;
        }

        public bool TrySendCommand(string command, out string answer)
        {
            if (!IsConnected)
            {
                answer = "ERR: 未连接";
                return false;
            }
            SentCommands.Add(command);
            if (RejectedCommands.Contains(command))
            {
                answer = "\aERR003\r\n";
                return false;
            }
            answer = CommandHandler != null ? CommandHandler(command) : string.Empty;
            if (answer != null && answer.Length > MaxReplyCharacters)
            {
                answer = null;
                return false;
            }
            return PmacPcommService.IsCleanAck(unchecked((int)0x80000000), answer);
        }

        public string ReadVariable(string variable)
        {
            if (!IsConnected)
            {
                return "ERR: 未连接";
            }
            ReadQueries.Add(variable);
            string response;
            if (VariableResponses.TryGetValue(variable, out response))
            {
                return response;
            }
            return string.Empty;
        }

        public MachineStatus GetStatus()
        {
            return PmacStageTelemetry.ReadMachineStatus(this);
        }
    }
}
