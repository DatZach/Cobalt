using Compiler.Server.Language;
using Nerdbank.Streams;

namespace Compiler
{
    public static partial class Program
    {
        private static async Task DoLanguageServer()
        {
            // TODO Use named pipes instead of stdio

            Console.SetOut(TextWriter.Null);

            var iStream = Console.OpenStandardInput();
            var oStream = Console.OpenStandardOutput();

            var server = new CobLanguageServer(
                iStream.UsePipeReader(),
                oStream.UsePipeWriter()
            );

            await server.Initialize();
            await server.WaitForExitAsync();
        }
    }
}
