using System;
using System.Collections.Generic;
using System.IO;
using UpperComputer.Models;
using ACadSharp.IO;

namespace UpperComputer.Services
{
    /// <summary>DXF 解析器：使用 ACadSharp 读取文件，并复用 DWG 的实体映射。</summary>
    public class DxfParser : ICadParser
    {
        private int _skipped;
        private int _blockCount;

        public int SkippedCount { get { return _skipped; } }
        public int BlockCount { get { return _blockCount; } }

        public List<GeoShape> ParseFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                throw new FileNotFoundException("图形文件不存在", path);
            }

            try
            {
                DwgParser mapper = new DwgParser();
                List<GeoShape> shapes = mapper.ParseDocument(
                    DxfReader.Read(path, new DxfReaderConfiguration(), null));
                _skipped = mapper.SkippedCount;
                _blockCount = mapper.BlockCount;
                return shapes;
            }
            catch (Exception ex)
            {
                throw new NotSupportedException("DXF 读取失败：" + ex.Message, ex);
            }
        }
    }
}
