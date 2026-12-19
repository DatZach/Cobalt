using Compiler.Ast;
using Compiler.CodeGeneration;
using Compiler.CodeGeneration.Artifacts;
using Compiler.Interpreter;
using Compiler.Lexer;
using Compiler.Server.Debug;
using Compiler.Server.Language;
using Nerdbank.Streams;
using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;

namespace Compiler
{
    public static class Program
    {
        internal static RuntimeConfig Config { get; private set; }

        internal static string SourceDirectory { get; private set; }

        internal static string LibraryDirectory { get; private set; }

        internal static string PreambleSource { get; private set; }

        internal static int PreambleLineCount { get; private set; }

        private static Stopwatch swCompiler;
        private static Stopwatch swRuntime;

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

        public static void DoCompileAndRun()
        {
            var messages = new MessageCollection();
            Artifact? artifact;

            swCompiler = Stopwatch.StartNew();
            try
            {
                var source = PreambleSource + FileSystem.ReadAllText(Config.EntrySourceFilePath);
                var tokens = Tokenizer.Tokenize(source, Config.EntrySourceFilePath, messages);
                var ast = Parser.Parse(tokens, messages);
                var compiler = CodeGeneration.Compiler.Compile(ast, messages);
                artifact = compiler.Artifact;
            }
            catch (FatalParserException ex)
            {
                messages.Add(Message.UncaughtException0, Token.EndOfStream, Token.EndOfStream, ex.Message);
                artifact = null;
            }
            catch (Exception ex)
            {
                messages.Add(Message.UncaughtException1, Token.EndOfStream, Token.EndOfStream, ex.Message, ex.StackTrace);
                artifact = null;
            }
            finally
            {
                swCompiler.Stop();
            }

            if (artifact == null)
            {
                Console.Write(messages);
                return;
            }
            else if (messages.Count > 0)
            {
                Console.Write(messages);

                if (messages.HasErrors)
                    return;
            }

            ArtifactFactory.Assemble(artifact);

            PrintCompilerState(artifact);
            PrintCompilerStatistics();
            
            if (artifact.ArtifactDirectives.Count == 0)
            {
                swRuntime = Stopwatch.StartNew();
                if (artifact.EntryFunction == null)
                {
                    Console.WriteLine("Aborting. No artifact specified, and no Main function exported.");
                    return;
                }

                try
                {
                    using var vm = new VirtualMachine(artifact);
                    vm.ExecuteFunction(artifact.EntryFunction);
                }
                catch 
                {
                    /* Squash */
                }

                swRuntime.Stop();

                PrintRuntimeStatistics();
            }
        }

        private static async Task DoLanguageServer()
        {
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

        private static async Task DoDebugServer()
        {
            //Console.SetOut(TextWriter.Null);

            var pipeStream = new NamedPipeServerStream(Config.PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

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

        private static void DoREPL()
        {
            const string StdinFilename = "<stdin>";

            RuntimeConfig.PrintHeader();
            Console.WriteLine();

            var messages = new MessageCollection();

            // BOOTSTRAP
            var source = PreambleSource + "\r\n=> function() { }";
            var tokens = Tokenizer.Tokenize(source, StdinFilename, messages);
            var ast = Parser.Parse(tokens, messages);
            var compiler = CodeGeneration.Compiler.Compile(ast, messages);
            var artifact = compiler.Artifact;

            using var vm = new VirtualMachine(artifact);
            vm.PushFrame(artifact.EntryFunction!, new List<Variable>(), null);

            while (true)
            {
                // READ
                source = "";
                do
                {
                    Console.Write(source.Length == 0 ? ">>> " : "... ");
                    var line = Console.ReadLine();
                    if (string.IsNullOrEmpty(line))
                        break;

                    source += line;
                } while (ResolveBraceStack(source) > 0);

                if (string.IsNullOrWhiteSpace(source))
                    continue;
                else if (source.Trim() == "exit")
                    break;

                FileSystem.OpenDocument(StdinFilename, source);

                // COMPILE
                messages = new MessageCollection();
                Function? jitFunction;
                try
                {
                    tokens = Tokenizer.Tokenize(source, StdinFilename, messages);
                    if (tokens.Count > 0 && !Tokenizer.IsKeyword(tokens[0].Type))
                    {
                        tokens = new[] { new Token(TokenType.FatArrow, "=>", StdinFilename, 0, 0) }
                                 .Concat(tokens)
                                 .ToList();
                    }

                    ast = Parser.Parse(tokens, messages);
                    jitFunction = compiler.CompileAddendum(artifact.EntryFunction!, ast);
                }
                catch (Exception ex)
                {
                    messages.Add(Message.UncaughtException1, Token.EndOfStream, Token.EndOfStream, ex.Message, ex.StackTrace);
                    jitFunction = null;
                }

                if (messages.HasErrors || jitFunction == null)
                {
                    Console.Write(messages);
                    continue;
                }

                // EXECUTE
                Variable? result = null;
                try
                {
                    result = vm.ExecuteFunctionInFrame(jitFunction);
                }
                catch { /* Squash, error already printed by VM */ }

                if (result == null)
                    continue;

                // PRINT
                Console.WriteLine(result.ToValueString());
                Console.WriteLine();
            }

            static int ResolveBraceStack(string value)
            {
                int braceStack = 0;
                var inString = false;
                var inChar = false;
                var inMultiLineComment = false;
                var inSingleLineComment = false;

                for (int i = 0; i < value.Length; ++i)
                {
                    var ch0 = value[i];
                    var ch1 = i < value.Length - 1 ? value[i + 1] : '\0';

                    if (!inString && !inChar)
                    {
                        if (ch0 == '/' && ch1 == '*')
                            inMultiLineComment = true;
                        else if (ch0 == '*' && ch1 == '/')
                            inMultiLineComment = false;
                        else if (ch0 == '/' && ch1 == '/')
                            inSingleLineComment = true;
                        else if (inSingleLineComment && ch0 == '\n')
                            inSingleLineComment = false;
                    }
                    else if (!inMultiLineComment && !inSingleLineComment)
                    {
                        if (ch0 == '"')
                            inString = !inString;
                        else if (ch0 == '\'')
                            inChar = !inChar;
                    }

                    if (inString || inChar || inMultiLineComment || inSingleLineComment)
                        continue;

                    if (ch0 == '{')
                        ++braceStack;
                    else if (ch0 == '}')
                        --braceStack;
                }

                return braceStack;
            }
        }

        private static void PrintCompilerState(Artifact artifact)
        {
            if (!Config.AssemblyVerboseOutput)
                return;

            Console.WriteLine("Artifacts");
            foreach (var directive in artifact.ArtifactDirectives)
                Console.WriteLine($"\t{directive}");
            Console.WriteLine();

            Console.WriteLine("Imports");
            foreach (var import in artifact.Imports)
                Console.WriteLine($"\t{import.Library} {import.SymbolName}");
            Console.WriteLine();

            Console.WriteLine("Exports");
            foreach (var export in artifact.Exports)
                Console.WriteLine($"\t{export}");
            Console.WriteLine();

            Console.WriteLine("Functions");
            for (var i = 0; i < artifact.Functions.Count; ++i)
            {
                var function = artifact.Functions[i];
                Console.WriteLine($"\t{i}\t{function.FullyQualifiedName}");
            }

            Console.WriteLine();

            Console.WriteLine("Globals");
            for (var i = 0; i < artifact.Globals.Count; i++)
            {
                var global = artifact.Globals[i];
                Console.WriteLine($"\t{i}\t{global}");
            }

            Console.WriteLine();

            Console.WriteLine("Modules");
            foreach (var module in artifact.Modules)
                Console.WriteLine($"\t{module.Name}");

            Console.WriteLine("Functions");
            for (var j = 0; j < artifact.Functions.Count; j++)
            {
                var function = artifact.Functions[j];
                if (function == artifact.EntryFunction)
                    continue;

                Console.WriteLine($"f{j}\t{function.FullyQualifiedName} -> {function.ReturnType}; .locals = {function.Locals.Count}; .cconv = {function.CallingConvention}");
                if (function.Body.Instructions.Count == 0)
                    Console.WriteLine("\t\t(EMPTY)");
                else for (var i = 0; i < function.Body.Instructions.Count; ++i)
                {
                    var inst = function.Body.Instructions[i];
                    foreach (var label in function.Body.Labels.Where(x => x.Location == i))
                        Console.WriteLine($"\t{label}:");

                    Console.WriteLine($"{i}\t\t{inst}");
                }

                Console.WriteLine();
            }

            Console.WriteLine();

            Console.WriteLine("Entry Point Function");
            if (artifact.EntryFunction == null)
                Console.WriteLine("(NOT DECLARED)");
            else
            {
                var function = artifact.EntryFunction;
                Console.WriteLine($"\t{function.FullyQualifiedName} -> {function.ReturnType}; .locals = {function.Locals.Count}; .cconv = {function.CallingConvention}");
                for (var i = 0; i < function.Body.Instructions.Count; ++i)
                {
                    var inst = function.Body.Instructions[i];
                    foreach (var label in function.Body.Labels.Where(x => x.Location == i))
                        Console.WriteLine($"\t{label}:");

                    Console.WriteLine($"{i}\t\t{inst}");
                }
            }

            Console.WriteLine();
        }

        private static void PrintCompilerStatistics()
        {
            if (Config.StatisticsVerboseOutputLevel <= 0)
                return;

            Console.WriteLine($"Compiled in {swCompiler.ElapsedMilliseconds}ms");
            if (Config.StatisticsVerboseOutputLevel > 1)
            {
                Console.WriteLine($"\tFile IO    {FileSystem.TotalMilliseconds}ms");
                Console.WriteLine($"\tTokenize   {Tokenizer.TotalMilliseconds}ms");
                Console.WriteLine($"\tAST        {Parser.TotalMilliseconds}ms");
                Console.WriteLine($"\tIM Compile {CodeGeneration.Compiler.TotalMilliseconds}ms");
                Console.WriteLine($"\tAssemble   {ArtifactFactory.TotalMilliseconds}ms");
            }

            Console.WriteLine();
        }

        private static void PrintRuntimeStatistics()
        {
            if (Config.StatisticsVerboseOutputLevel > 1)
            {
                Console.WriteLine($"Runtime complete in {swRuntime.ElapsedMilliseconds}ms");
            }
        }
    }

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
            else if (OptionalArgument("--language-server", false))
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
            Console.WriteLine("\t[SourceFile] [--server]"); // TODO Improve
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

    internal enum eRunMode
    {
        None,
        CompileAndRun,
        LanguageServer,
        DebugServer,
        REPL
    }
}