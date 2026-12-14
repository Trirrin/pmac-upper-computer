using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UpperComputer.Models;

namespace UpperComputer.Tests.Helpers
{
    /// <summary>
    /// Minimal model of PMAC program-buffer entry behind <see cref="FakePmacService"/>: OPEN PROG, statement
    /// entry while a buffer is open, CLOSE, and LIST PROG.
    /// </summary>
    internal sealed class FakePmacController
    {
        private static readonly Regex OpenProgPattern = new Regex(@"^OPEN PROG (\d+)", RegexOptions.IgnoreCase);
        private static readonly Regex ListProgPattern = new Regex(@"^LIST PROG (\d+)$", RegexOptions.IgnoreCase);

        private readonly Dictionary<int, List<string>> _programs = new Dictionary<int, List<string>>();
        private List<string> _entry;
        private int _entryNumber;

        public FakePmacController(FakePmacService service)
        {
            service.CommandHandler = Handle;
        }

        /// <summary>A statement the controller refuses, whether it is an on-line command or entered into a program buffer.</summary>
        public string RejectedStatement { get; set; }

        /// <summary>Reply the controller gives to LIST PROG instead of a listing, such as BEL + ERRnnn.</summary>
        public string ListErrorReply { get; set; }

        /// <summary>Applied to every listing, to reproduce layout differences between stored and listed text.</summary>
        public Func<string, string> ListingTransform { get; set; }

        public List<string> GetProgram(int number)
        {
            List<string> lines;
            return _programs.TryGetValue(number, out lines) ? lines : null;
        }

        public void SetProgram(int number, params string[] lines)
        {
            _programs[number] = new List<string>(lines);
        }

        private string Handle(string command)
        {
            if (command == RejectedStatement)
            {
                return "\aERR003\r\n";
            }

            Match open = OpenProgPattern.Match(command);
            if (open.Success)
            {
                _entryNumber = int.Parse(open.Groups[1].Value, CultureInfo.InvariantCulture);
                _entry = new List<string>();
                return string.Empty;
            }

            if (string.Equals(command, "CLOSE", StringComparison.OrdinalIgnoreCase))
            {
                if (_entry != null)
                {
                    _programs[_entryNumber] = _entry;
                    _entry = null;
                }
                return string.Empty;
            }

            if (_entry != null)
            {
                _entry.Add(command);
                return string.Empty;
            }

            Match list = ListProgPattern.Match(command);
            if (!list.Success)
            {
                return string.Empty;
            }

            if (ListErrorReply != null)
            {
                return ListErrorReply;
            }

            List<string> lines = GetProgram(int.Parse(list.Groups[1].Value, CultureInfo.InvariantCulture));
            if (lines == null || lines.Count == 0)
            {
                return string.Empty;
            }
            string listed = string.Join("\r\n", lines.ToArray());
            return ListingTransform != null ? ListingTransform(listed) : listed;
        }
    }

    /// <summary>Presets for the variable reads the executor and installer make before moving anything.</summary>
    internal static class FakeStage
    {
        public static void SetStage(FakePmacService service, double xMm, double yMm)
        {
            service.IsConnected = true;
            service.VariableResponses["#1P #2P"] = Format(xMm * StageBounds.CountsPerMm, yMm * StageBounds.CountsPerMm);
            service.VariableResponses["M145 M245"] = "1 1";
            service.VariableResponses["M137 M237 M140 M240"] = "0 0 1 1";
            service.VariableResponses["I113 I114 I213 I214"] = "260000 -118000 160000 -49000";
            service.VariableResponses["I190 I290"] = "1 1";
        }

        public static void SetPosition(FakePmacService service, double xMm, double yMm)
        {
            service.VariableResponses["#1P #2P"] = Format(xMm * StageBounds.CountsPerMm, yMm * StageBounds.CountsPerMm);
        }

        public static void SetMoving(FakePmacService service, bool moving)
        {
            service.VariableResponses["M137 M237 M140 M240"] = moving ? "1 1 0 0" : "0 0 1 1";
        }

        private static string Format(double xCounts, double yCounts)
        {
            return xCounts.ToString("0.####", CultureInfo.InvariantCulture)
                + " " + yCounts.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
