using System.Collections.Generic;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>图形文件解析抽象：第二阶段 Mock 实现，后续阶段补真实 DXF/DWG 解析。</summary>
    public interface ICadParser
    {
        /// <summary>解析图形文件，返回机床坐标系下的图元列表。</summary>
        List<GeoShape> ParseFile(string path);
    }
}
