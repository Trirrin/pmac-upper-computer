using System;
using System.IO;
using System.Text;
using UpperComputer.Models;

namespace UpperComputer.Tests.Helpers
{
    internal sealed class TempDirectory : IDisposable
    {
        private readonly string _rootPath;

        public TempDirectory()
        {
            _rootPath = Path.Combine(Path.GetTempPath(), "UpperComputer.Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_rootPath);
        }

        public string GetPath(string fileName)
        {
            return Path.Combine(_rootPath, fileName);
        }

        public string WriteAscii(string fileName, string content)
        {
            string path = GetPath(fileName);
            File.WriteAllText(path, content, Encoding.ASCII);
            return path;
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_rootPath))
                {
                    Directory.Delete(_rootPath, true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    internal static class CadTestFixtures
    {
        public static LineShape MakeLine(double x1, double y1, double x2, double y2)
        {
            return new LineShape
            {
                Start = new GeoPoint(x1, y1),
                End = new GeoPoint(x2, y2),
                Layer = "0"
            };
        }

        public static int CountToken(string text, string token)
        {
            int count = 0;
            int index = 0;
            while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += token.Length;
            }
            return count;
        }

        private static string BuildSampleDxf()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("0").AppendLine("SECTION").AppendLine("2").AppendLine("HEADER");
            sb.AppendLine("9").AppendLine("$ACADVER").AppendLine("1").AppendLine("AC1015");
            sb.AppendLine("9").AppendLine("$INSUNITS").AppendLine("70").AppendLine("4");
            sb.AppendLine("0").AppendLine("ENDSEC");
            sb.AppendLine("0").AppendLine("SECTION").AppendLine("2").AppendLine("ENTITIES");

            sb.AppendLine("0").AppendLine("LINE").AppendLine("100").AppendLine("AcDbEntity").AppendLine("8").AppendLine("轮廓");
            sb.AppendLine("100").AppendLine("AcDbLine");
            sb.AppendLine("10").AppendLine("0.0").AppendLine("20").AppendLine("0.0");
            sb.AppendLine("11").AppendLine("120.0").AppendLine("21").AppendLine("80.0");

            sb.AppendLine("0").AppendLine("CIRCLE").AppendLine("100").AppendLine("AcDbEntity").AppendLine("8").AppendLine("轮廓");
            sb.AppendLine("100").AppendLine("AcDbCircle");
            sb.AppendLine("10").AppendLine("60.0").AppendLine("20").AppendLine("40.0");
            sb.AppendLine("40").AppendLine("20.0");

            sb.AppendLine("0").AppendLine("ARC").AppendLine("100").AppendLine("AcDbEntity").AppendLine("8").AppendLine("轮廓");
            sb.AppendLine("100").AppendLine("AcDbCircle");
            sb.AppendLine("10").AppendLine("60.0").AppendLine("20").AppendLine("40.0");
            sb.AppendLine("40").AppendLine("32.0");
            sb.AppendLine("100").AppendLine("AcDbArc");
            sb.AppendLine("50").AppendLine("0.0").AppendLine("51").AppendLine("90.0");

            sb.AppendLine("0").AppendLine("LWPOLYLINE").AppendLine("100").AppendLine("AcDbEntity").AppendLine("8").AppendLine("边框");
            sb.AppendLine("100").AppendLine("AcDbPolyline");
            sb.AppendLine("90").AppendLine("4").AppendLine("70").AppendLine("1");
            sb.AppendLine("10").AppendLine("0.0").AppendLine("20").AppendLine("0.0");
            sb.AppendLine("10").AppendLine("120.0").AppendLine("20").AppendLine("0.0");
            sb.AppendLine("10").AppendLine("120.0").AppendLine("20").AppendLine("80.0");
            sb.AppendLine("10").AppendLine("0.0").AppendLine("20").AppendLine("80.0");

            sb.AppendLine("0").AppendLine("LWPOLYLINE").AppendLine("100").AppendLine("AcDbEntity").AppendLine("8").AppendLine("槽");
            sb.AppendLine("100").AppendLine("AcDbPolyline");
            sb.AppendLine("90").AppendLine("2").AppendLine("70").AppendLine("0");
            sb.AppendLine("10").AppendLine("20.0").AppendLine("20").AppendLine("60.0");
            sb.AppendLine("42").AppendLine("0.4142");
            sb.AppendLine("10").AppendLine("50.0").AppendLine("20").AppendLine("60.0");

            sb.AppendLine("0").AppendLine("ENDSEC");
            sb.AppendLine("0").AppendLine("EOF");
            return sb.ToString();
        }

        public static string WriteSampleDxf(TempDirectory temp, string fileName = "sample.dxf")
        {
            return temp.WriteAscii(fileName, BuildSampleDxf());
        }

        /// <summary>Builds a minimal DXF with two PART block inserts (one rotated 90 degrees and scaled 2x).</summary>
        public static string BuildBlockDxf()
        {
            return string.Join("\r\n", new string[]
            {
                "0", "SECTION", "2", "HEADER", "9", "$INSUNITS", "70", "4", "0", "ENDSEC",
                "0", "SECTION", "2", "TABLES",
                "0", "TABLE", "2", "LAYER", "70", "1",
                "0", "LAYER", "2", "RED", "70", "0", "62", "1", "6", "CONTINUOUS",
                "0", "ENDTAB", "0", "ENDSEC",
                "0", "SECTION", "2", "BLOCKS",
                "0", "BLOCK", "8", "0", "2", "PART", "70", "0", "10", "0.0", "20", "0.0", "30", "0.0",
                "0", "LWPOLYLINE", "8", "0", "90", "4", "70", "1",
                "10", "0.0", "20", "0.0", "10", "40.0", "20", "0.0",
                "10", "40.0", "20", "20.0", "10", "0.0", "20", "20.0",
                "0", "CIRCLE", "8", "0", "10", "20.0", "20", "10.0", "30", "0.0", "40", "8.0",
                "0", "ENDBLK", "8", "0", "0", "ENDSEC",
                "0", "SECTION", "2", "ENTITIES",
                "0", "INSERT", "8", "0", "2", "PART",
                "10", "100.0", "20", "50.0", "41", "1.0", "42", "1.0", "50", "0.0",
                "0", "INSERT", "8", "0", "2", "PART",
                "10", "200.0", "20", "50.0", "41", "2.0", "42", "2.0", "50", "90.0",
                "0", "LINE", "8", "RED", "10", "-100.0", "20", "-100.0", "11", "-60.0", "21", "-100.0",
                "0", "ENDSEC", "0", "EOF"
            });
        }
    }
}
