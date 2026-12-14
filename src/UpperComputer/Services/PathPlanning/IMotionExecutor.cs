using System;
using System.Collections.Generic;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning
{
    public enum MotionExecutorState
    {
        Idle = 0,
        Running = 1,
        Paused = 2,
        Completed = 3,
        Stopped = 4
    }

    public sealed class MotionExecutionProgress
    {
        public double CurrentTimeMs { get; }
        public double TotalTimeMs { get; }
        public int SampleIndex { get; }
        public TrajectorySample CurrentSample { get; }
        public MotionExecutorState State { get; }

        public MotionExecutionProgress(
            double currentTimeMs,
            double totalTimeMs,
            int sampleIndex,
            TrajectorySample currentSample,
            MotionExecutorState state)
        {
            CurrentTimeMs = currentTimeMs;
            TotalTimeMs = totalTimeMs;
            SampleIndex = sampleIndex;
            CurrentSample = currentSample;
            State = state;
        }
    }

    public sealed class MotionExecutionCompleted
    {
        public bool CompletedNormally { get; }
        public string Message { get; }

        public MotionExecutionCompleted(bool completedNormally, string message)
        {
            CompletedNormally = completedNormally;
            Message = message ?? string.Empty;
        }
    }

    /// <summary>Stage 3/4 execution seam: Stage 1 ships SimulatedMotionExecutor; Stage 3 attaches PmacMotionExecutor.</summary>
    public interface IMotionExecutor
    {
        string DisplayName { get; }
        bool IsSimulated { get; }
        MotionExecutorState State { get; }
        double PlaybackSpeed { get; set; }
        double CurrentTimeMs { get; }
        double TotalTimeMs { get; }

        event Action<MotionExecutionProgress> ProgressChanged;
        event Action<MotionExecutionCompleted> Completed;

        void Load(MotionPlan plan);
        void Start();
        void Pause();
        void Resume();
        void Stop();
        void SeekToTimeMs(double timeMs);
    }

    /// <summary>Deterministic offline trajectory playback executor driven by caller/UI timer ticks.</summary>
    public sealed class SimulatedMotionExecutor : IMotionExecutor
    {
        private IReadOnlyList<TrajectorySample> _samples = new TrajectorySample[0];
        private double _playbackSpeed = 1.0;
        private double _currentTimeMs;
        private double _totalTimeMs;
        private int _currentIndex;

        public string DisplayName { get { return "离线轨迹仿真执行器"; } }
        public bool IsSimulated { get { return true; } }
        public MotionExecutorState State { get; private set; }
        public double CurrentTimeMs { get { return _currentTimeMs; } }
        public double TotalTimeMs { get { return _totalTimeMs; } }

        public double PlaybackSpeed
        {
            get { return _playbackSpeed; }
            set
            {
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    return;
                }
                _playbackSpeed = Math.Max(0.25, Math.Min(10.0, value));
            }
        }

        public event Action<MotionExecutionProgress> ProgressChanged;
        public event Action<MotionExecutionCompleted> Completed;

        public void Load(MotionPlan plan)
        {
            _samples = plan != null ? plan.SimulatedTrajectory : new TrajectorySample[0];
            _currentTimeMs = 0.0;
            _currentIndex = 0;
            _totalTimeMs = _samples.Count > 0 ? _samples[_samples.Count - 1].TimeMs : 0.0;
            State = MotionExecutorState.Idle;
            RaiseProgress();
        }

        public void Start()
        {
            if (_samples.Count == 0)
            {
                State = MotionExecutorState.Completed;
                RaiseCompleted(true, "Empty trajectory.");
                return;
            }
            if (State == MotionExecutorState.Completed || _currentTimeMs >= _totalTimeMs)
            {
                _currentTimeMs = 0.0;
                _currentIndex = 0;
            }
            State = MotionExecutorState.Running;
            RaiseProgress();
        }

        public void Pause()
        {
            if (State == MotionExecutorState.Running)
            {
                State = MotionExecutorState.Paused;
                RaiseProgress();
            }
        }

        public void Resume()
        {
            if (State == MotionExecutorState.Paused)
            {
                State = MotionExecutorState.Running;
                RaiseProgress();
            }
        }

        public void Stop()
        {
            _currentTimeMs = 0.0;
            _currentIndex = 0;
            State = MotionExecutorState.Stopped;
            RaiseProgress();
        }

        public void SeekToTimeMs(double timeMs)
        {
            if (_samples.Count == 0)
            {
                _currentTimeMs = 0.0;
                _currentIndex = 0;
                RaiseProgress();
                return;
            }
            _currentTimeMs = Math.Max(0.0, Math.Min(_totalTimeMs, timeMs));
            _currentIndex = FindSampleIndex(_currentTimeMs);
            if (State == MotionExecutorState.Completed && _currentTimeMs < _totalTimeMs)
            {
                State = MotionExecutorState.Paused;
            }
            RaiseProgress();
        }

        /// <summary>Advances simulation clock by realDeltaMs * PlaybackSpeed; returns true while still running.</summary>
        public bool AdvanceByRealMs(double realDeltaMs)
        {
            if (State != MotionExecutorState.Running || _samples.Count == 0)
            {
                return false;
            }

            _currentTimeMs += Math.Max(0.0, realDeltaMs) * _playbackSpeed;
            if (_currentTimeMs >= _totalTimeMs)
            {
                _currentTimeMs = _totalTimeMs;
                _currentIndex = _samples.Count - 1;
                State = MotionExecutorState.Completed;
                RaiseProgress();
                RaiseCompleted(true, "Simulation playback completed.");
                return false;
            }

            _currentIndex = FindSampleIndex(_currentTimeMs);
            RaiseProgress();
            return true;
        }

        public TrajectorySample GetCurrentSample()
        {
            if (_samples.Count == 0)
            {
                return null;
            }
            return _samples[Math.Max(0, Math.Min(_samples.Count - 1, _currentIndex))];
        }

        private int FindSampleIndex(double timeMs)
        {
            int lo = 0;
            int hi = _samples.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (_samples[mid].TimeMs <= timeMs)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return lo;
        }

        private void RaiseProgress()
        {
            Action<MotionExecutionProgress> handler = ProgressChanged;
            if (handler != null)
            {
                handler(new MotionExecutionProgress(
                    _currentTimeMs,
                    _totalTimeMs,
                    _currentIndex,
                    GetCurrentSample(),
                    State));
            }
        }

        private void RaiseCompleted(bool ok, string msg)
        {
            Action<MotionExecutionCompleted> handler = Completed;
            if (handler != null)
            {
                handler(new MotionExecutionCompleted(ok, msg));
            }
        }
    }
}
