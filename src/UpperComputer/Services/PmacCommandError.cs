using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace UpperComputer.Services
{
    /// <summary>Decodes the reply PMAC gives to a rejected on-line command.</summary>
    internal static class PmacCommandError
    {
        private static readonly Dictionary<string, string> Meanings =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "001", "程序执行中不允许该命令" },
                { "002", "密码错误" },
                { "003", "数据错误或无法识别的命令" },
                { "004", "非法字符或串口校验错误" },
                { "005", "缓冲区未打开" },
                { "006", "缓冲区空间不足" },
                { "007", "缓冲区已被占用，应先 CLOSE" },
                { "009", "程序结构错误" },
                { "010", "同一电机的正负超程限位同时置位" },
                { "011", "上一运动尚未完成" },
                { "012", "坐标系内有电机处于开环" },
                { "013", "坐标系内有电机未激活" },
                { "014", "坐标系内没有电机" },
                { "015", "未指向有效的程序缓冲区" },
                { "016", "程序结构不完整，如缺少 ENDWHILE" },
                { "017", "电机已离开停止位置，不能恢复运行" },
                { "018", "运动中不能进行相位参考" },
                { "019", "CCBUFFER 中存有运动时不能改变位置" }
            };

        /// <summary>
        /// With I6=1 PMAC answers a rejected command with BEL followed by ERRnnn (SRM, I6 Error Reporting
        /// Mode); the code is replaced by its meaning from the SRM table.
        /// </summary>
        public static string Describe(string answer)
        {
            string text = StripControlCharacters(answer).Trim();
            if (text.Length == 0)
            {
                return "控制器无应答";
            }

            Match match = Regex.Match(text, @"ERR\s*(\d{3})", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                return text;
            }

            string code = match.Groups[1].Value;
            string meaning;
            return Meanings.TryGetValue(code, out meaning)
                ? "ERR" + code + "：" + meaning
                : "ERR" + code;
        }

        /// <summary>True when PMAC rejected the command with this ERR code.</summary>
        public static bool IsError(string answer, string code)
        {
            return Regex.IsMatch(StripControlCharacters(answer), @"\bERR\s*" + code + @"\b", RegexOptions.IgnoreCase);
        }

        private static string StripControlCharacters(string answer)
        {
            StringBuilder cleaned = new StringBuilder();
            if (answer != null)
            {
                for (int i = 0; i < answer.Length; i++)
                {
                    if (!char.IsControl(answer[i]))
                    {
                        cleaned.Append(answer[i]);
                    }
                }
            }
            return cleaned.ToString();
        }
    }
}
