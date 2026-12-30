using System.Diagnostics;
using Compiler.Server.Language;

namespace Compiler
{
    public static partial class Program
    {
        private static async Task DoLanguageServer()
        {
            // TODO Use named pipes instead of stdio

            //#if DEBUG
            //while (!Debugger.IsAttached)
            //    Thread.Sleep(1);
            //#endif

            Console.SetOut(TextWriter.Null);

            var iStream = Console.OpenStandardInput();
            var oStream = Console.OpenStandardOutput();

            var server = new CobLanguageServer(
                iStream,
                oStream
            );

            await server.Initialize();
            await server.WaitForExitAsync();
        }

        /*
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
           
           var server = new CobLanguageServer(
               iStream,
               oStream
           );
           
           await server.Initialize();
           await server.WaitForExitAsync();
           
           pipeStream.Close();
         */
    }
}
