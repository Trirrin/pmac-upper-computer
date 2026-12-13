using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>下位机通信抽象：第二阶段 Mock 实现，后续阶段替换为 PcommServer 实现。</summary>
    public interface IPmacService
    {
        bool IsConnected { get; }

        /// <summary>选择并打开设备。</summary>
        bool Connect();

        /// <summary>关闭设备、释放连接。</summary>
        void Disconnect();

        /// <summary>下发运动 / 控制指令，返回应答文本。</summary>
        string SendCommand(string command);

        /// <summary>读取 I / M / P 变量，返回应答文本。</summary>
        string ReadVariable(string variable);

        /// <summary>轮询电机状态。</summary>
        MachineStatus GetStatus();
    }
}
