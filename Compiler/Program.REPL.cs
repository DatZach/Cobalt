using Compiler.Ast;
using Compiler.CodeGeneration.Artifacts;
using Compiler.Interpreter;
using Compiler.Lexer;

namespace Compiler
{
    public static partial class Program
    {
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
        }

        private static int ResolveBraceStack(string value)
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
}
