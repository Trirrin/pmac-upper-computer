using System.Diagnostics;
using System.Linq;

namespace UpperComputer.Services
{
    internal static class HostInstances
    {
        /// <summary>
        /// PIDs of the other running copies of this program. A copy that is connected polls the controller,
        /// and PMAC keeps those polls in a program buffer that is open.
        /// </summary>
        public static int[] OtherThanCurrent()
        {
            Process current = Process.GetCurrentProcess();
            return Process.GetProcessesByName(current.ProcessName)
                .Where(process => process.Id != current.Id)
                .Select(process => process.Id)
                .ToArray();
        }
    }
}
