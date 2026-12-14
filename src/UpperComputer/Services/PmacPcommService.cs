using System;
using UpperComputer.Models;
using PCOMMSERVERLib;

namespace UpperComputer.Services
{
    /// <summary>
    /// PcommServer COM transport: SelectDevice -> Open -> GetResponse / GetResponseEx; Close on disconnect.
    /// </summary>
    public class PmacPcommService : IPmacService
    {
        // PcommServer packs the exchange status into the top nibble of the status word; the rest is the character count.
        private const int StatusMask = unchecked((int)0xF0000000);
        private const int StatusEndOfTransmission = unchecked((int)0x80000000);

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

        public bool TrySendCommand(string command, out string answer)
        {
            answer = null;
            if (!IsConnected)
            {
                answer = "ERR: 未连接";
                return false;
            }

            string raw = null;
            int status = 0;
            try
            {
                _pmac.GetResponseEx(_pmacNumber, command, true, out raw, out status);
            }
            catch (Exception ex)
            {
                answer = "ERR: " + ex.Message;
                return false;
            }

            answer = raw;
            return IsCleanAck(status, raw);
        }

        /// <summary>
        /// True only when PMAC terminated the reply with its ACK and reported no command error.
        /// With I6=1 a rejected command is answered with BEL followed by ERRnnn (SRM, I6 Error Reporting Mode).
        /// </summary>
        internal static bool IsCleanAck(int status, string answer)
        {
            if ((status & StatusMask) != StatusEndOfTransmission)
            {
                return false;
            }
            return answer == null
                || (answer.IndexOf('\a') < 0 && !PmacStageTelemetry.IsErrorResponse(answer));
        }

        public MachineStatus GetStatus()
        {
            return PmacStageTelemetry.ReadMachineStatus(this);
        }
    }
}
