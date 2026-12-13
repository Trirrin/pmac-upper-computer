using System;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>Mock 通信：不接板子，返回假坐标与假状态，供界面联调。</summary>
    public class MockPmacService : IPmacService
    {
        private readonly Random _rand = new Random();
        private double _posX;
        private double _posY;

        public bool IsConnected { get; private set; }

        public bool Connect()
        {
            IsConnected = true;
            _posX = 0;
            _posY = 0;
            return true;
        }

        public void Disconnect()
        {
            IsConnected = false;
        }

        public string SendCommand(string command)
        {
            return IsConnected ? "OK" : "ERR: 未连接";
        }

        public string ReadVariable(string variable)
        {
            return IsConnected ? "0" : "ERR: 未连接";
        }

        public MachineStatus GetStatus()
        {
            if (IsConnected)
            {
                _posX = Math.Round(_posX + (_rand.NextDouble() - 0.5) * 2, 2);
                _posY = Math.Round(_posY + (_rand.NextDouble() - 0.5) * 2, 2);
            }

            return new MachineStatus
            {
                PosX = _posX,
                PosY = _posY,
                IsHomed = IsConnected,
                AlarmText = "无",
                ConnectionText = IsConnected ? "Mock 已连接" : "未连接"
            };
        }
    }
}
