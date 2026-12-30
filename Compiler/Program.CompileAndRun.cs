using Compiler.Ast;
using Compiler.CodeGeneration;
using Compiler.CodeGeneration.Artifacts;
using Compiler.Interpreter;
using Compiler.Lexer;
using System.Diagnostics;

namespace Compiler
{
    public static partial class Program
    {
        private static Stopwatch swCompiler;
        private static Stopwatch swRuntime;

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
}
