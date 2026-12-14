using System;
using System.IO;

namespace UpperComputer.Tests.Helpers
{
    /// <summary>Resolves repository-level sample drawings from any test output directory.</summary>
    internal static class SampleRepository
    {
        public static string SamplesDirectory { get; }

        static SampleRepository()
        {
            DirectoryInfo dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "Samples");
                if (Directory.Exists(candidate) && File.Exists(Path.Combine(dir.FullName, "UpperComputer.sln")))
                {
                    SamplesDirectory = candidate;
                    return;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate the repository Samples directory.");
        }

        public static string GetSamplePath(string fileName)
        {
            string path = Path.Combine(SamplesDirectory, fileName);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Missing sample file: " + path);
            }
            return path;
        }
    }
}
