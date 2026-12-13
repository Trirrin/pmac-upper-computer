using System;
using System.Collections.Generic;
using System.IO;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>
    /// CAD 文件的统一入口：按扩展名分派到 DWG（ACadSharp）、DXF（自研解析器）与 .ucg 工程。
    /// 界面打开、命令行 --parse / --nc / --dxf 都走这里，避免三处各判断一次扩展名。
    /// </summary>
    public static class CadFileParser
    {
        public static List<GeoShape> Parse(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("路径为空", "path");
            }
            string ext = Path.GetExtension(path);
            if (string.Equals(ext, ".dwg", StringComparison.OrdinalIgnoreCase))
            {
                return new DwgParser().ParseFile(path);
            }
            if (string.Equals(ext, ShapeFile.Extension, StringComparison.OrdinalIgnoreCase))
            {
                return ShapeFile.Load(path);
            }
            return new DxfParser().ParseFile(path);
        }

        /// <summary>判断扩展名是否属于可直接打开的图纸/工程。</summary>
        public static bool IsSupported(string path)
        {
            string ext = Path.GetExtension(path);
            return string.Equals(ext, ".dwg", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".dxf", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ShapeFile.Extension, StringComparison.OrdinalIgnoreCase);
        }
    }
}
