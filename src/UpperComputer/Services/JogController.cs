using System;
using System.Globalization;

namespace UpperComputer.Services
{
    public enum JogKey
    {
        Left,
        Right,
        Up,
        Down
    }

    public enum JogDirection
    {
        None = 0,
        Positive = 1,
        Negative = -1
    }

    /// <summary>X/Y jog state machine for PMAC #1/#2; suppresses repeats and stops only active axes unless forced.</summary>
    public sealed class JogController
    {
        public const double MinSpeedMmPerSec = 0.5;
        public const double MaxSpeedMmPerSec = 50.0;
        public const double DefaultSpeedMmPerSec = 10.0;

        private readonly IPmacService _service;
        private double _speedMmPerSec = DefaultSpeedMmPerSec;
        private double? _appliedSpeedX;
        private double? _appliedSpeedY;
        private bool _leftHeld;
        private bool _rightHeld;
        private bool _upHeld;
        private bool _downHeld;

        public JogController(IPmacService service)
        {
            if (service == null)
            {
                throw new ArgumentNullException("service");
            }
            _service = service;
        }

        public double SpeedMmPerSec { get { return _speedMmPerSec; } }
        public JogDirection XDirection { get; private set; }
        public JogDirection YDirection { get; private set; }
        public bool IsMoving { get { return XDirection != JogDirection.None || YDirection != JogDirection.None; } }
        public string LastError { get; private set; }

        public double SetSpeed(double speedMmPerSec)
        {
            double clamped = double.IsNaN(speedMmPerSec) || double.IsInfinity(speedMmPerSec)
                ? DefaultSpeedMmPerSec
                : Math.Max(MinSpeedMmPerSec, Math.Min(MaxSpeedMmPerSec, speedMmPerSec));

            if (Math.Abs(clamped - _speedMmPerSec) > 1e-6)
            {
                _speedMmPerSec = clamped;
                _appliedSpeedX = null;
                _appliedSpeedY = null;
            }
            return _speedMmPerSec;
        }

        public void HandleKeyDown(JogKey key)
        {
            if (!_service.IsConnected)
            {
                LastError = "未连接";
                return;
            }
            if (IsKeyHeld(key))
            {
                return;
            }

            SetKeyState(key, true);
            SyncAxis(IsXKey(key));
        }

        public void HandleKeyUp(JogKey key)
        {
            SetKeyState(key, false);
            SyncAxis(IsXKey(key));
        }

        public void StopAll(bool forceStop)
        {
            _leftHeld = false;
            _rightHeld = false;
            _upHeld = false;
            _downHeld = false;

            bool stopX = XDirection != JogDirection.None || forceStop;
            bool stopY = YDirection != JogDirection.None || forceStop;

            if (stopX)
            {
                SendStop(true);
            }
            if (stopY)
            {
                SendStop(false);
            }
        }

        public void OnConnectionChanged()
        {
            _appliedSpeedX = null;
            _appliedSpeedY = null;
            if (!_service.IsConnected)
            {
                _leftHeld = false;
                _rightHeld = false;
                _upHeld = false;
                _downHeld = false;
                XDirection = JogDirection.None;
                YDirection = JogDirection.None;
            }
        }

        private static bool IsXKey(JogKey key)
        {
            return key == JogKey.Left || key == JogKey.Right;
        }

        private bool IsKeyHeld(JogKey key)
        {
            switch (key)
            {
                case JogKey.Left: return _leftHeld;
                case JogKey.Right: return _rightHeld;
                case JogKey.Up: return _upHeld;
                default: return _downHeld;
            }
        }

        private void SetKeyState(JogKey key, bool held)
        {
            switch (key)
            {
                case JogKey.Left: _leftHeld = held; break;
                case JogKey.Right: _rightHeld = held; break;
                case JogKey.Up: _upHeld = held; break;
                case JogKey.Down: _downHeld = held; break;
            }
        }

        private JogDirection DesiredDirection(bool isX)
        {
            // Machine axis polarity: #1+ moves right, #2+ moves down (so Up = #2J-, Down = #2J+).
            bool pos = isX ? _rightHeld : _downHeld;
            bool neg = isX ? _leftHeld : _upHeld;
            if (pos && !neg) return JogDirection.Positive;
            if (neg && !pos) return JogDirection.Negative;
            return JogDirection.None;
        }

        private void SyncAxis(bool isX)
        {
            JogDirection desired = DesiredDirection(isX);
            JogDirection current = isX ? XDirection : YDirection;
            if (desired == current)
            {
                return;
            }

            if (desired == JogDirection.None)
            {
                SendStop(isX);
                return;
            }

            if (!_service.IsConnected)
            {
                LastError = "未连接";
                return;
            }

            if (!EnsureSpeedApplied(isX))
            {
                return;
            }

            string motor = isX ? "#1" : "#2";
            string cmd = motor + (desired == JogDirection.Positive ? "J+" : "J-");
            string resp = _service.SendCommand(cmd);
            if (PmacStageTelemetry.IsErrorResponse(resp))
            {
                LastError = resp;
                return;
            }

            SetAxisDirection(isX, desired);
            LastError = null;
        }

        private bool EnsureSpeedApplied(bool isX)
        {
            double? applied = isX ? _appliedSpeedX : _appliedSpeedY;
            if (applied.HasValue && Math.Abs(applied.Value - _speedMmPerSec) <= 1e-6)
            {
                return true;
            }

            string varName = isX ? "I122" : "I222";
            string cmd = varName + "=" + _speedMmPerSec.ToString("0.###", CultureInfo.InvariantCulture);
            string resp = _service.SendCommand(cmd);
            if (PmacStageTelemetry.IsErrorResponse(resp))
            {
                LastError = resp;
                return false;
            }

            if (isX)
            {
                _appliedSpeedX = _speedMmPerSec;
            }
            else
            {
                _appliedSpeedY = _speedMmPerSec;
            }
            return true;
        }

        private void SendStop(bool isX)
        {
            SetAxisDirection(isX, JogDirection.None);
            if (!_service.IsConnected)
            {
                return;
            }

            string cmd = isX ? "#1J/" : "#2J/";
            string resp = _service.SendCommand(cmd);
            if (PmacStageTelemetry.IsErrorResponse(resp))
            {
                LastError = resp;
            }
            else
            {
                LastError = null;
            }
        }

        private void SetAxisDirection(bool isX, JogDirection direction)
        {
            if (isX)
            {
                XDirection = direction;
            }
            else
            {
                YDirection = direction;
            }
        }
    }
}
