using Compiler.Ast;
using Compiler.CodeGeneration;
using Compiler.CodeGeneration.Artifacts;
using Compiler.Interpreter;
using Compiler.Lexer;
using OmniSharp.Extensions.DebugAdapter.Protocol.Events;
using OmniSharp.Extensions.DebugAdapter.Protocol.Models;
using System.Text;
using Message = Compiler.Ast.Message;
using Thread = OmniSharp.Extensions.DebugAdapter.Protocol.Models.Thread;
using Variable = OmniSharp.Extensions.DebugAdapter.Protocol.Models.Variable;

namespace Compiler.Server.Debug.Services
{
    internal class DebuggerService
    {
        public const int VarIndex_None = 0;
        public const int VarIndex_Registers = 1;
        public const int VarIndex_Locals = 2;

        public ExceptionDetails? LastError { get; private set; }

        private bool? signalIsRunning;
        private SteppingGranularity? singleStep;
        private SteppingDirection singleStepDirection;
        private int singleStepFrameDepth;
        private VirtualMachine? vm;
        private Task? vmTask;
        private Artifact? artifact;
        private CodeGeneration.Compiler? compiler;

        private readonly List<CobBreakpoint> breakpoints;
        private readonly HashSet<string> exceptionFilters;
        private readonly CobDebugServer debugServer;

        public DebuggerService(CobDebugServer debugServer)
        {
            this.debugServer = debugServer;

            breakpoints = new List<CobBreakpoint>();
            exceptionFilters = new HashSet<string>();
        }

        public void Start()
        {
            LastError = null;
            signalIsRunning = true;
            singleStep = null;

            if (vm == null)
            {
                var messages = new MessageCollection();

                try
                {
                    var source = Program.PreambleSource + FileSystem.ReadAllText(Program.Config.EntrySourceFilePath);
                    var tokens = Tokenizer.Tokenize(source, Program.Config.EntrySourceFilePath, messages);
                    var ast = Parser.Parse(tokens, messages);
                    compiler = CodeGeneration.Compiler.Compile(ast, messages);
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

                if (artifact == null || artifact.EntryFunction == null)
                {
                    SendOutput(OutputEventCategory.StandardError, messages.ToString());
                    return;
                }

                vm = new VirtualMachine(artifact);
                vm.OnExceptionOccurred += VirtualMachine_OnExceptionOccurred;
                vm.PushFrame(artifact.EntryFunction, new List<CodeGeneration.Artifacts.Variable>(), null);

                vmTask = Task.Factory.StartNew(Task_VirtualMachine);
            }
        }

        private void Task_VirtualMachine()
        {
            var isRunning = signalIsRunning.GetValueOrDefault(false);
            while (vm != null)
            {
                var wasRunning = isRunning;

                var lSignalIsRunning = signalIsRunning;
                if (lSignalIsRunning != null)
                {
                    isRunning = lSignalIsRunning.Value;
                    signalIsRunning = null;
                }

                if (breakpoints.Count > 0 && wasRunning)
                {
                    var frame = vm.PeekFrame()!;
                    for (var i = 0; isRunning && i < breakpoints.Count; ++i)
                    {
                        var breakpoint = breakpoints[i];
                        if (breakpoint.IsTriggered(frame))
                        {
                            if (breakpoint.LogMessage != null)
                                SendOutputLine(OutputEventCategory.Console, breakpoint.LogMessage);
                            else
                                isRunning = false;
                        }
                    }
                }

                if (isRunning)
                {
                    try
                    {
                        vm.Tick();
                    }
                    catch
                    {
                        signalIsRunning = null;
                        debugServer.Interface.SendStopped(new StoppedEvent { AllThreadsStopped = true });
                        while (signalIsRunning != true)
                            System.Threading.Thread.Sleep(1);

                        debugServer.Interface.SendTerminated(new TerminatedEvent());
                        vm = null;
                        break;
                    }
                }

                if (isRunning && singleStep != null)
                {
                    wasRunning = isRunning;

                    var frame = vm.PeekFrame()!;
                    var instructions = frame.Function.Body.Instructions;
                    if (singleStep == SteppingGranularity.Statement)
                    {
                        var instruction = instructions[frame.IP];
                        if (singleStepDirection == SteppingDirection.In)
                        {
                            if (instruction.DebugSymbol != null)
                                isRunning = false;
                        }
                        else if (singleStepDirection == SteppingDirection.Over)
                        {
                            if (vm.Stack.Count == singleStepFrameDepth)
                            {
                                Instruction? lastInstructionForCurrentLine = null;
                                int? seenLine = null;
                                for (int i = frame.IP; i < instructions.Count; ++i)
                                {
                                    var cInst = instructions[i];
                                    if (cInst.DebugSymbol == null)
                                        continue;

                                    if (seenLine == null)
                                        seenLine = cInst.DebugSymbol.StartToken.Line;
                                    else if (cInst.DebugSymbol.StartToken.Line > seenLine)
                                        break;

                                    lastInstructionForCurrentLine = cInst;
                                }

                                if (instruction == lastInstructionForCurrentLine)
                                    isRunning = false;
                            }
                        }
                        else if (singleStepDirection == SteppingDirection.Out)
                        {
                            if (instruction.DebugSymbol != null && vm.Stack.Count < singleStepFrameDepth)
                                isRunning = false;
                        }
                    }
                    else if (singleStep == SteppingGranularity.Line)
                    {
                        frame.Function.ResolveSourceCodeRangeForIP(frame.IP, out var currentLine, out _, out _, out _, out _);
                        var lineInstruction = instructions.LastOrDefault(
                            x => x.DebugSymbol != null
                              && x.DebugSymbol.StartToken.Line == currentLine
                        );

                        if (instructions[frame.IP] == lineInstruction)
                            isRunning = false;
                    }
                    else if (singleStep == SteppingGranularity.Instruction)
                        isRunning = false;
                }

                if (isRunning != wasRunning)
                {
                    if (isRunning)
                        debugServer.Interface.SendContinued(new ContinuedEvent { AllThreadsContinued = true });
                    else
                        debugServer.Interface.SendStopped(new StoppedEvent { AllThreadsStopped = true });
                }
            }
        }

        private void VirtualMachine_OnExceptionOccurred(string errorName, string stackTrace, Exception? nativeException)
        {
            if (exceptionFilters.Contains("*") || exceptionFilters.Contains(errorName))
                return;

            LastError = new ExceptionDetails
            {
                Message = nativeException?.Message ?? errorName,
                TypeName = nativeException?.GetType().Name ?? errorName,
                FullTypeName = nativeException?.GetType().FullName ?? $"error.{errorName}",
                StackTrace = stackTrace
            };
            
            debugServer.Interface.SendStopped(new StoppedEvent
            {
                Reason = StoppedEventReason.Exception,
                Description = "PAUSED ON ERROR",
                PreserveFocusHint = false,
                Text = errorName,
                ThreadId = 0,
                AllThreadsStopped = true
            });

            // NOTE This handler is called within the Long Running .NET Task responsible for executing the VM
            //      We must  wait for the Client to request our stack trace and the subsequent exception info
            //      before we continue because the VM will dispatch an UnwindException which terminates the Task
            //      and the VM, which destroys the context that the Client requires to display the exception info
            while (LastError != null)
                System.Threading.Thread.Sleep(1);
        }

        public void SetExceptionFilters(IReadOnlyList<string> filters)
        {
            exceptionFilters.Clear();
            foreach (var x in filters)
                exceptionFilters.Add(x);
        }

        public void ClearException()
        {
            LastError = null;
        }

        public void Stop()
        {
            signalIsRunning = false;
            vm = null;

            debugServer.Shutdown();
        }

        public void Restart()
        {
            signalIsRunning = false;
            vm = null;

            while (vmTask != null && !vmTask.IsCompleted)
                System.Threading.Thread.Sleep(1);

            Start();
        }

        public void Pause()
        {
            signalIsRunning = false;
        }

        public void StepOver(SteppingGranularity granularity)
        {
            if (vm == null)
                return;

            singleStepDirection = SteppingDirection.Over;
            singleStepFrameDepth = vm.Stack.Count;
            singleStep = granularity;
            signalIsRunning = true;
        }

        public void StepIn(SteppingGranularity granularity)
        {
            if (vm == null)
                return;

            singleStepDirection = SteppingDirection.In;
            singleStepFrameDepth = vm.Stack.Count;
            singleStep = granularity;
            signalIsRunning = true;
        }

        public void StepOut(SteppingGranularity granularity)
        {
            if (vm == null)
                return;

            singleStepDirection = SteppingDirection.Out;
            singleStepFrameDepth = vm.Stack.Count;
            singleStep = granularity;
            signalIsRunning = true;
        }

        public IReadOnlyList<StackFrame> ResolveStackTrace()
        {
            if (vm == null || artifact == null)
                return Array.Empty<StackFrame>();

            var result = new List<StackFrame>();
            foreach (var frame in vm.Stack)
            {
                frame.Function.ResolveSourceCodeRangeForIP(
                    frame.IP,
                    out var startLine, out var startColumn,
                    out var endLine, out var endColumn,
                    out var filename
                );
                result.Add(new StackFrame
                {
                    Id = result.Count,
                    Name = frame.Function.Name,
                    Source  = new Source
                    {
                        Name = Path.GetFileNameWithoutExtension(filename),
                        Path = filename
                    },
                    Line = startLine,
                    Column = startColumn,
                    EndLine = endLine,
                    EndColumn = endColumn,
                    InstructionPointerReference = ResolveInstructionPointerReference(frame, frame.IP)
                });
            }

            return result;
        }

        public IReadOnlyList<Breakpoint> ResolveBreakpoints()
        {
            return breakpoints.Select(x => new Breakpoint
            {
                Source = new Source { Path = x.Path },
                Line = x.Line,
                Column = x.Column,
                Verified = true
            }).ToList();
        }

        public void UpdateBreakpoints(string source, Container<SourceBreakpoint> newBreakpoints)
        {
            var result = new List<CobBreakpoint>();

            result.AddRange(breakpoints.Where(x => x.Path != source));
            result.AddRange(newBreakpoints.Select(x => new CobBreakpoint(this, source, x.Line, x.Column, x.Condition, x.LogMessage)));

            breakpoints.Clear();
            breakpoints.AddRange(result);
        }

        public IReadOnlyList<Scope> ResolveVariableScopes()
        {
            return new[]
            {
                new Scope
                {
                    Name = "Locals",
                    PresentationHint = "locals",
                    VariablesReference = VarIndex_Locals
                },
                new Scope
                {
                    Name = "Registers",
                    PresentationHint = "registers",
                    VariablesReference = VarIndex_Registers
                }
            };
        }

        public IReadOnlyList<Variable> ResolveVariables(int variableIndex)
        {
            if (variableIndex == VarIndex_Registers)
                return ResolveRegisters();
            else if (variableIndex == VarIndex_Locals)
            {
                var locals = ResolveLocals();
                locals = locals.Where(x => x.NamedVariables == null).ToList();
                return locals;
            }
            else
            {
                var locals = ResolveLocals();
                locals = locals.Where(x => x.NamedVariables == variableIndex).ToList();
                return locals;
            }

            return Array.Empty<Variable>();
        }

        public IReadOnlyList<Variable> ResolveRegisters()
        {
            if (vm == null)
                return Array.Empty<Variable>();

            var frame = vm.PeekFrame();
            if (frame == null)
                return Array.Empty<Variable>();

            var result = new List<Variable>();

            result.Add(new Variable
            {
                Name = "IP",
                Value = ResolveInstructionPointerReference(frame, frame.IP) ?? "<unset>"
            });

            for (var i = 0; i < frame.Registers.Length; i++)
            {
                var register = frame.Registers[i];
                result.Add(new Variable { Name = $"r{i}", Value = register?.ToValueString() ?? "<unset>" });
            }

            return result;
        }

        public IReadOnlyList<Variable> ResolveLocals()
        {
            if (vm == null)
                return Array.Empty<Variable>();

            var frame = vm.PeekFrame();
            if (frame == null)
                return Array.Empty<Variable>();

            // TODO Resolve value string for properties

            var result = new List<Variable>();

            var dives = new Stack<(int Index, CodeGeneration.Artifacts.Variable Value)>();
            var variablesReference = VarIndex_Locals;

            foreach (var argument in frame.Arguments.Where(x => x != null))
            {
                int referenceIndex;
                if (argument.Type == eCobType.Record)
                {
                    referenceIndex = ++variablesReference;
                    dives.Push((referenceIndex, argument));
                }
                else
                    referenceIndex = VarIndex_None;

                result.Add(new Variable
                {
                    Name = frame.Function.Parameters[IndexOf(frame.Arguments, argument)].Name,
                    Type = argument.Type.ToString(),
                    Value = argument.ToValueString(),
                    VariablesReference = referenceIndex
                });
            }

            foreach (var local in frame.Locals.Where(x => x != null))
            {
                int referenceIndex;
                if (local.Type == eCobType.Record)
                {
                    referenceIndex = ++variablesReference;
                    dives.Push((referenceIndex, local));
                }
                else
                    referenceIndex = VarIndex_None;

                result.Add(new Variable
                {
                    Name = frame.Function.Locals[IndexOf(frame.Locals, local)].Name,
                    Type = local.Type.ToString(),
                    Value = local.ToValueString(),
                    VariablesReference = referenceIndex
                });
            }

            while (dives.Count > 0)
            {
                var dive = dives.Pop();
                for (var i = 0; i < dive.Value.RecordValue.Length; i++)
                {
                    var member = dive.Value.RecordValue[i];
                    var memberMeta = dive.Value.Type.TagRecord!.FindField(i);

                    int referenceIndex;
                    if (member.Type == eCobType.Record)
                    {
                        referenceIndex = ++variablesReference;
                        dives.Push((referenceIndex, member));
                    }
                    else
                        referenceIndex = VarIndex_None;

                    result.Add(new Variable
                    {
                        Name = memberMeta?.Name ?? "<unknown>",
                        Type = member.Type.ToString(),
                        Value = member.ToValueString(),
                        VariablesReference = referenceIndex,
                        NamedVariables = dive.Index
                    });
                }
            }

            return result;

            int IndexOf(IList<CodeGeneration.Artifacts.Variable> list, CodeGeneration.Artifacts.Variable value)
            {
                for (int i = 0; i < list.Count; ++i)
                {
                    if (list[i] == value)
                        return i;
                }

                return -1;
            }
        }

        public CodeGeneration.Artifacts.Variable? Evaluate(string expression, int frameId)
        {
            if (vm == null || artifact == null || compiler == null)
                return null;

            int idx;
            var frame = vm.PeekFrame(frameId);
            if (frame == null)
                return null;

            // QUICK EVALUATE
            if ((idx = IndexOf(frame.Function.Parameters, expression)) != -1)
                return frame.Arguments[idx];

            if ((idx = IndexOf(frame.Function.Locals, expression)) != -1)
                return frame.Locals[idx];


            // JIT EVALUATE
            const string DebugEvalFilename = "<debug-eval>";

            var messages = new MessageCollection();

            Function? jitFunction;
            try
            {
                var source = expression;

                FileSystem.OpenDocument(DebugEvalFilename, source);
                var tokens = Tokenizer.Tokenize(source, DebugEvalFilename, messages);
                if (tokens.Count > 0 && !Tokenizer.IsKeyword(tokens[0].Type))
                {
                    tokens = new[] { new Token(TokenType.FatArrow, "=>", DebugEvalFilename, 0, 0) }
                             .Concat(tokens)
                             .ToList();
                }
                
                var ast = Parser.Parse(tokens, messages);
                jitFunction = compiler.CompileAddendum(frame.Function, ast);
            }
            catch (FatalParserException ex)
            {
                messages.Add(Message.UncaughtException0, Token.EndOfStream, Token.EndOfStream, ex.Message);
                jitFunction = null;
            }
            catch (Exception ex)
            {
                messages.Add(Message.UncaughtException1, Token.EndOfStream, Token.EndOfStream, ex.Message, ex.StackTrace);
                jitFunction = null;
            }

            if (jitFunction == null || messages.HasErrors)
                throw new Exception(messages.ToString());

            var oldUserPanicCallback = vm.UserPanicCallback;
            exceptionFilters.Add("*");
            try
            {
                var result = vm.ExecuteFunctionInFrame(jitFunction);
                return result;
            }
            finally
            {
                exceptionFilters.Remove("*");
                vm.UserPanicCallback = oldUserPanicCallback;
            }

            int IndexOf(IReadOnlyList<CodeGeneration.Artifacts.Variable> list, string name)
            {
                for (int i = 0; i < list.Count; ++i)
                {
                    if (list[i].Name == name)
                        return i;
                }

                return -1;
            }
        }

        public IReadOnlyList<DisassembledInstruction> Disassemble()
        {
            if (vm == null)
                return Array.Empty<DisassembledInstruction>();

            var frame = vm.PeekFrame();
            if (frame == null)
                return Array.Empty<DisassembledInstruction>();

            var result = new List<DisassembledInstruction>();
            for (var i = 0; i < frame.Function.Body.Instructions.Count; ++i)
            {
                var instruction = frame.Function.Body.Instructions[i];
                
                result.Add(new DisassembledInstruction
                {
                    Address = ResolveInstructionPointerReference(frame, i) ?? "0",
                    Instruction = instruction.DebugSymbol?.Boundary switch
                    {
                        eInstructionBoundary.Expression => "# " + instruction,
                        eInstructionBoundary.Statement  => "$ " + instruction,
                        _ => "  " + instruction
                    },
                    Location = new Source { Path = instruction.DebugSymbol?.StartToken.Filename },
                    Line = instruction.DebugSymbol?.StartToken.Line,
                    Column = instruction.DebugSymbol?.StartToken.Column,
                    EndLine = instruction.DebugSymbol?.EndToken.Line,
                    EndColumn = instruction.DebugSymbol?.EndToken.Column
                });
            }

            return result;
        }

        public GotoTarget? ResolveGoToTarget(string? path, int line)
        {
            if (vm == null)
                return null;

            var frame = vm.PeekFrame();
            if (frame == null)
                return null;

            for (int ip = 0; ip < frame.Function.Body.Instructions.Count; ++ip)
            {
                frame.Function.ResolveSourceCodeRangeForIP(
                    ip,
                    out var startLine, out var startColumn,
                    out var endLine, out var endColumn,
                    out var filename
                );

                if (path == null || filename == null
                ||  !string.Equals(filename, path, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (endLine == null && startLine != line)
                    continue;
                else if (startLine > line || endLine < line)
                    continue;

                return new GotoTarget
                {
                    Id = ip,
                    Label = $"Line {line}",
                    Line = startLine,
                    Column = startColumn,
                    EndLine = endLine,
                    EndColumn = endColumn,
                    InstructionPointerReference = ip.ToString("G")
                };
            }

            return null;
        }

        public void GoTo(int id)
        {
            if (vm == null)
                return;

            var frame = vm.PeekFrame();
            if (frame == null)
                return;

            signalIsRunning = false;
            frame.IP = id;

            debugServer.Interface.SendStopped(new StoppedEvent { AllThreadsStopped = true, ThreadId = 0 });
        }

        private void SendOutputLine(OutputEventCategory category, string value) => SendOutput(category, value + Environment.NewLine);
        private void SendOutput(OutputEventCategory category, string value)
        {
            if (category == OutputEventCategory.Console)
                value = EvaluateInterpolation(value);

            debugServer.Interface.SendOutput(new OutputEvent
            {
                Category = category,
                Output = value
            });
            return;

            string EvaluateInterpolation(string value)
            {
                var sb = new StringBuilder(value.Length);

                int i = value.IndexOf('{'), j = 0;
                for (; i != -1; i = value.IndexOf('{', i + 1))
                {
                    sb.Append(value.Substring(j, i - j));
                    var k = value.IndexOf('}', i + 1);
                    if (k == -1) break;
                    var expression = value.Substring(i + 1, k - i - 1);
                    var result = Evaluate(expression, 0);
                    sb.Append(result?.ToValueString() ?? "(null)");

                    j = k + 1;
                    i = k;
                }

                sb.Append(value.Substring(j, value.Length - j));

                return sb.ToString();
            }
        }

        private string? ResolveInstructionPointerReference(VirtualMachine.Frame frame, int offset)
        {
            if (artifact == null)
                return null;

            return "0x" + (artifact.Functions.IndexOf(frame.Function) * 0x1000 + offset).ToString("X8");
        }

        private sealed record CobBreakpoint(
            DebuggerService Debugger,
            string Path,
            int Line,
            int? Column,
            string? Condition,
            string? LogMessage
        ) {
            public bool IsTriggered(VirtualMachine.Frame frame)
            {
                var token = frame.Function.Body.Instructions[frame.IP].DebugSymbol?.StartToken;
                if (token == null)
                    return false;

                if (!Path.Equals(token.Filename, StringComparison.OrdinalIgnoreCase)
                ||  Line != token.Line - Program.PreambleLineCount + 1)
                    return false;

                if (Condition != null)
                    return Debugger.Evaluate(Condition, 0)?.Value is long and 1;

                return true;
            }
        }
    }

    internal enum SteppingDirection
    {
        Over,
        In,
        Out
    }
}
