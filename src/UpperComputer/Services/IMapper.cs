using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>坐标映射接口：像素坐标 ↔ 机床坐标。</summary>
    public interface IMapper
    {
        GeoPoint PixelToMachine(GeoPoint pixel);
        GeoPoint MachineToPixel(GeoPoint machine);
    }
}
