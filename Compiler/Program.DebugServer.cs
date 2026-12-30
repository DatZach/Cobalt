using Compiler.Server.Debug;
using System.IO.Pipes;

namespace Compiler
{
    public static partial class Program
    {
        private static async Task DoDebugServer()
        {
            var pipeStream = new NamedPipeServerStream(
                Config.PipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous
            );

            await pipeStream.WaitForConnectionAsync();

            var iStream = pipeStream;
            var oStream = pipeStream;

            var server = new CobDebugServer(
                iStream,
                oStream
            );

            await server.Initialize();
            await server.WaitForExitAsync();

            pipeStream.Close();
        }
    }
}
