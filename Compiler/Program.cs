namespace Compiler
{
    public static partial class Program
    {
        internal static RuntimeConfig Config { get; private set; }

        internal static string SourceDirectory { get; private set; }

        internal static string LibraryDirectory { get; private set; }

        internal static string PreambleSource { get; private set; }

        internal static int PreambleLineCount { get; private set; }

        public static async Task Main(string[] args)
        {
            Config = RuntimeConfig.FromCommandLine(args);
            if (Config == null)
            {
                RuntimeConfig.PrintHelp();
                return;
            }

            EstablishEnvironment();

            switch (Config.Mode)
            {
                case eRunMode.CompileAndRun:
                    DoCompileAndRun();
                    break;

                case eRunMode.LanguageServer:
                    await DoLanguageServer();
                    break;

                case eRunMode.DebugServer:
                    await DoDebugServer();
                    break;

                case eRunMode.REPL:
                    DoREPL();
                    break;
            }
        }

        private static void EstablishEnvironment()
        {
            var asm = typeof(Program).Assembly;
            SourceDirectory = Path.GetDirectoryName(Config.EntrySourceFilePath);
            LibraryDirectory = Config.LibraryDirectory ?? Path.Combine(Path.GetDirectoryName(asm.Location), "Library");

            PreambleSource = Config.PreambleSource ?? $"import Library;{Environment.NewLine}{Environment.NewLine}";
            PreambleLineCount = PreambleSource.Count(x => x == '\n');
        }
    }

    internal enum eRunMode
    {
        None,
        CompileAndRun,
        LanguageServer,
        DebugServer,
        REPL
    }
}