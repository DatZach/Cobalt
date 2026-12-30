using System.Reflection;

namespace Compiler
{
    internal sealed class RuntimeConfig
    {
        public eRunMode Mode { get; init; }

        public string? EntrySourceFilePath { get; init; }

        public string? LibraryDirectory { get; init; }

        public string? PreambleSource { get; init; }

        public string? FasmPath { get; init; }

        public bool FasmVerboseOutput { get; init; }

        public bool AstVerboseOutput { get; init; }

        public bool AssemblyVerboseOutput { get; init; }

        public int StatisticsVerboseOutputLevel { get; init; }

        public string? PipeName { get; init; }

        private RuntimeConfig()
        {
            // NOTE Private ctor to enforce factory pattern
        }

        public static RuntimeConfig? FromCommandLine(string[] args)
        {
            eRunMode mode;
            string? pipeName = null;
            if (args.Length == 0)
                mode = eRunMode.REPL;
            else if ((pipeName = OptionalArgument<string?>("--language-server")) != null)
                mode = eRunMode.LanguageServer;
            else if ((pipeName = OptionalArgument<string?>("--debug")) != null)
                mode = eRunMode.DebugServer;
            else if (args.Length >= 1 && !args[0].StartsWith("--"))
                mode = eRunMode.CompileAndRun;
            else
                return null;

            return new RuntimeConfig
            {
                Mode = mode,
                EntrySourceFilePath = args.FirstOrDefault(),
                LibraryDirectory = OptionalArgument<string>("--library-directory"),
                PreambleSource = OptionalArgument<string>("--preamble"),
                FasmPath = OptionalArgument<string>("--fasm"),
                FasmVerboseOutput = OptionalArgument("--fasm-verbose", false),
                AstVerboseOutput = OptionalArgument("--ast-verbose", false),
                AssemblyVerboseOutput = OptionalArgument("--asm-verbose", false),
                StatisticsVerboseOutputLevel = OptionalArgument("--stats-verbose", 0),
                PipeName = pipeName
            };

            T? OptionalArgument<T>(string key, T? fallback = default)
            {
                var arg = args.FirstOrDefault(x => x.StartsWith(key));
                if (arg != null && typeof(T) == typeof(bool))
                    return (T)(object)true;

                var value = arg?.Split('=').ElementAtOrDefault(1);
                if (value == null)
                    return fallback;

                return (T)Convert.ChangeType(value, typeof(T));
            }
        }

        public static void PrintHelp()
        {
            PrintHeader();
            //Console.WriteLine("\t[SourceFile] [--server]"); // TODO Improve
        }

        public static void PrintHeader()
        {
            var asm = Assembly.GetExecutingAssembly();
            var aiva = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            var version = aiva?.InformationalVersion;
            if (version != null)
            {
                var parts = version.Split('+');
                if (parts.Length == 2)
                    version = string.Join('-', parts[0], parts[1][..7]);
            }
            else
                version = "UNKNOWN";

            Console.WriteLine($"Cobalt v{version}");
        }
    }
}
