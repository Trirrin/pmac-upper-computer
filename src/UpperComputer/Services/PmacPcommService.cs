using System;
using UpperComputer.Models;
using PCOMMSERVERLib;

namespace UpperComputer.Services
{
    /// <summary>
    /// PcommServer 通信封装。调用方式对照示例工程 Form1.cs：
    /// SelectDevice → Open → GetResponse / GetResponseEx；关闭时 Close。
    /// 第二阶段只保留骨架与异常保护，真实链路待连板调试。
    /// </summary>
    public class PmacPcommService : IPmacService
    {
        private PmacDeviceClass _pmac;
        private int _pmacNumber;

        public bool IsConnected { get; private set; }

        public bool Connect()
        {
            try
            {
                _pmac = new PmacDeviceClass();

                bool selectOk = false;
                _pmac.SelectDevice(0, out _pmacNumber, out selectOk);
                if (!selectOk)
                {
                    IsConnected = false;
                    return false;
                }

                bool openOk = false;
                _pmac.Open(_pmacNumber, out openOk);
                IsConnected = openOk;
                return openOk;
            }
            catch (Exception ex)
            {
                IsConnected = false;
                Console.WriteLine("Connect 异常：" + ex.Message);
                return false;
            }
        }

        public void Disconnect()
        {
            if (IsConnected && _pmac != null)
            {
                try { _pmac.Close(_pmacNumber); }
                catch (Exception ex) { Console.WriteLine("Close 异常：" + ex.Message); }
            }
            IsConnected = false;
        }

        public string SendCommand(string command)
        {
            if (!IsConnected) return "ERR: 未连接";
            string ans = null;
            try { _pmac.GetResponse(_pmacNumber, command, out ans); }
            catch (Exception ex) { ans = "ERR: " + ex.Message; }
            return ans;
        }

        public string ReadVariable(string variable)
        {
            if (!IsConnected) return "ERR: 未连接";
            string ans = null;
            int status = 0;
            try { _pmac.GetResponseEx(_pmacNumber, variable, true, out ans, out status); }
            catch (Exception ex) { ans = "ERR: " + ex.Message; }
            return ans;
        }

        public MachineStatus GetStatus()
        {
            double px = 0, py = 0;
            if (IsConnected)
            {
                double.TryParse(ReadVariable("M211"), out px);
                double.TryParse(ReadVariable("M212"), out py);
            }

            return new MachineStatus
            {
                PosX = px,
                PosY = py,
                IsHomed = IsConnected,
                AlarmText = "无",
                ConnectionText = IsConnected ? "PcommServer 已连接" : "未连接"
            };
        }
    }
}
