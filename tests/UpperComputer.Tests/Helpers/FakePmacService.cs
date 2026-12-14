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
            return new MachineStatus
            {
                ConnectionText = IsConnected ? "PcommServer 已连接" : "未连接"
            };
        }
    }
}
