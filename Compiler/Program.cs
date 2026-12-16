using Compiler.Ast;
using Compiler.Ast.Expressions;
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
using PipeOptions = System.IO.Pipes.PipeOptions;

namespace Compiler
{
    public static class Program
    {
        internal static RuntimeConfig Config { get; private set; }

        internal static string SourceDirectory { get; private set; }

        internal static string LibraryDirectory { get; private set; }

        internal static string PreambleSource { get; private set; }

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
                messages.Print();
                return;
            }
            else if (messages.Count > 0)
            {
                messages.Print();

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
                    VirtualMachine.ExecuteFunction(artifact, artifact.EntryFunction);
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
            RuntimeConfig.PrintHeader();
            Console.WriteLine();

            var messages = new MessageCollection();
            
            string source;
            IReadOnlyList<Token> tokens;
            ScriptExpression ast;

            source = PreambleSource + "\r\n=> function() { }";
            tokens = Tokenizer.Tokenize(source, "<stdin>", messages);
            ast = Parser.Parse(tokens, messages);
            var compiler = CodeGeneration.Compiler.Compile(ast, messages);
            var artifact = compiler.Artifact;

            using var vm = new VirtualMachine(artifact);
            vm.Push(artifact.EntryFunction, new List<Variable>(), null);

            while (true)
            {
                Console.Write(">>> ");
                var line = Console.ReadLine()?.Trim();
                if (string.IsNullOrEmpty(line) || line == "exit")
                    break;

                messages = new MessageCollection();
                try
                {
                    if (line.StartsWith("var") || line.StartsWith("function")) // TODO All keywords...
                        source = line;
                    else
                        source = "=> " + line;

                    tokens = Tokenizer.Tokenize(source, "<stdin>", messages);
                    ast = Parser.Parse(tokens, messages);
                    var jitFunction = compiler.CompileAddendum(artifact.EntryFunction, ast);

                    if (messages.Count > 0)
                    {
                        messages.Print();

                        if (messages.HasErrors)
                        {
                            messages.Clear();
                            continue;
                        }
                    }

                    Variable? result = null;
                    try
                    {
                        result = vm.ExecuteREPL(artifact, jitFunction);
                    }
                    catch (InvalidOperationException ex)
                    {
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.Write("PANIC! ");
                        Console.ForegroundColor = ConsoleColor.Gray;
                        Console.WriteLine(ex.Message);
                    }

                    if (result == null)
                        continue;

                    Console.WriteLine(result.ToValueString());
                }
                //#if !DEBUG
                catch (Exception ex)
                {
                    messages.Add(Message.UncaughtException1, Token.EndOfStream, Token.EndOfStream, ex.Message, ex.StackTrace);
                    continue;
                }
                //#endif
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
            var fvi = FileVersionInfo.GetVersionInfo(asm.Location);
            var version = fvi.FileVersion;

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