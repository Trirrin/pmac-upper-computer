using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>What loading the machine settings found.</summary>
    public sealed class MachineSettingsLoadResult
    {
        /// <summary>The saved settings, or the defaults when there is no file or it could not be read.</summary>
        public MachineSettings Settings { get; }

        /// <summary>Null when the file was read or does not exist; otherwise why it could not be read.</summary>
        public string Error { get; }

        public MachineSettingsLoadResult(MachineSettings settings, string error)
        {
            Settings = settings;
            Error = error;
        }
    }

    /// <summary>Keeps the workbench's machine settings in one JSON file.</summary>
    public static class MachineSettingsStore
    {
        public const string FileName = "machine-settings.json";

        /// <summary>%LOCALAPPDATA%\UpperComputer\machine-settings.json</summary>
        public static string DefaultFilePath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "UpperComputer",
                    FileName);
            }
        }

        /// <summary>Reads the settings at <paramref name="path"/>; without a file they are the defaults.</summary>
        public static MachineSettingsLoadResult Load(string path)
        {
            if (!File.Exists(path))
            {
                return new MachineSettingsLoadResult(new MachineSettings(), null);
            }

            try
            {
                // ReadAllText goes by the byte order mark, so the file may also come from an editor that writes one.
                string json = File.ReadAllText(path);
                // Anything but an object would be read as "no settings named" without a word of complaint.
                if (!json.TrimStart().StartsWith("{", StringComparison.Ordinal))
                {
                    return Failed("文件内容不是机床设置。");
                }

                MachineSettings settings;
                using (MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                {
                    settings = (MachineSettings)new DataContractJsonSerializer(typeof(MachineSettings)).ReadObject(stream);
                }

                return new MachineSettingsLoadResult(settings, null);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SerializationException || e is XmlException)
            {
                return Failed(e.Message);
            }
        }

        /// <summary>Writes <paramref name="settings"/>; throws when the file cannot be written.</summary>
        public static void Save(MachineSettings settings, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            using (FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                new DataContractJsonSerializer(typeof(MachineSettings)).WriteObject(stream, settings);
            }
        }

        private static MachineSettingsLoadResult Failed(string reason)
        {
            return new MachineSettingsLoadResult(new MachineSettings(), reason);
        }
    }
}
