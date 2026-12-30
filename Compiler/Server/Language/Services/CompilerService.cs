using Compiler.Ast;
using Compiler.CodeGeneration;
using Compiler.CodeGeneration.Artifacts;
using Compiler.Lexer;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Collections.Concurrent;
using MessageType = Compiler.Ast.MessageType;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Compiler.Server.Language.Services
{
    internal sealed class CompilerService
    {
        private readonly Dictionary<DocumentUri, Workspace> workspaces;
        private readonly ConcurrentQueue<DocumentUri> parseQueue;
        private readonly AutoResetEvent parseDebounceSemaphore;
        private DateTime parseDebounceTimestamp;

        private readonly CobLanguageServer languageServer;

        public CompilerService(CobLanguageServer languageServer)
        {
            this.languageServer = languageServer;

            workspaces = new Dictionary<DocumentUri, Workspace>();
            parseQueue = new ConcurrentQueue<DocumentUri>();
            parseDebounceSemaphore = new AutoResetEvent(false);
        }

        public void Initialize()
        {
            Task.Factory.StartNew(Task_WorkspaceParse);
        }

        public void OpenWorkspace(DocumentUri uri)
        {
            if (workspaces.ContainsKey(uri))
                return;

            var workspace = new Workspace(uri, languageServer);
            workspaces.Add(uri, workspace);
        }

        public void CloseWorkspace(DocumentUri uri)
        {
            workspaces.Remove(uri);
        }

        public void OpenDocument(DocumentUri uri, string content)
        {
            var path = uri.GetFileSystemPath();

            FileSystem.OpenDocument(path, content);

            EnqueueParse(uri);
        }

        public void CloseDocument(DocumentUri uri)
        {
            var path = uri.GetFileSystemPath();
            FileSystem.CloseDocument(path);
        }

        public void ChangeDocument(DocumentUri uri, Container<TextDocumentContentChangeEvent> changes)
        {
            var path = uri.GetFileSystemPath();

            foreach (var change in changes)
                FileSystem.ChangeDocument(path, change.Text, change.Range);

            EnqueueParse(uri);
        }

        private void EnqueueParse(DocumentUri uri)
        {
            parseQueue.Enqueue(uri);
            parseDebounceTimestamp = DateTime.UtcNow;
            parseDebounceSemaphore.Set();
        }

        public Workspace? ResolveWorkspaceForDocumentUri(DocumentUri uri)
        {
            return workspaces.Values.FirstOrDefault(x => x.IsPathRootedInWorkspace(uri));
        }

        public IReadOnlyList<Workspace> ResolveWorkspaces()
        {
            return workspaces.Values.ToList();
        }

        private void Task_WorkspaceParse()
        {
            const int DebounceMs = 150;

            while (true)
            {
                parseDebounceSemaphore.WaitOne();

                while ((DateTime.UtcNow - parseDebounceTimestamp).Milliseconds < DebounceMs)
                    Thread.Sleep(1); // Task.Delay?
                
                parseDebounceSemaphore.Reset();

                var targetWorkspaces = new HashSet<Workspace>();
                while (parseQueue.TryDequeue(out var documentUri))
                {
                    var workspace = ResolveWorkspaceForDocumentUri(documentUri);
                    if (workspace != null)
                        targetWorkspaces.Add(workspace);
                }

                foreach (var workspace in targetWorkspaces)
                    workspace.Parse();
            }
        }
    }

    internal sealed class Workspace
    {
        public string RootDirectory { get; }

        public string? EntrySourceFilePath { get; private set; }

        public Artifact? Artifact { get; private set; }

        private readonly MessageCollection messages;
        private readonly CobLanguageServer languageServer;

        public Workspace(DocumentUri rootDirectoryUri, CobLanguageServer languageServer)
        {
            RootDirectory = Path.GetFullPath(rootDirectoryUri.GetFileSystemPath());
            this.languageServer = languageServer;

            messages = new MessageCollection();
        }

        public bool IsPathRootedInWorkspace(DocumentUri uri)
        {
            var path = Path.GetFullPath(uri.GetFileSystemPath());
            return path.StartsWith(RootDirectory, StringComparison.OrdinalIgnoreCase);
        }

        // TODO Cleanup these functions, could actually merge everything into a single function body
        public bool ResolveContext(DocumentUri documentUri, Position position,
            out IReadOnlyList<string>? dereferencePath,
            out string? identifier,
            out IReadOnlyCollection<IScopeContext>? contextStack,
            out IScopeContext? localContext
        )
        {
            var contents = FileSystem.ReadAllText(documentUri.GetFileSystemPath());
            if (!ResolveExpressionAtPosition(contents, position, out dereferencePath, out identifier))
            {
                contextStack = null;
                localContext = null;
                return false;
            }

            var context = ResolveContextAtPosition(documentUri, position);
            if (context == null)
            {
                contextStack = null;
                localContext = null;
                return false;
            }

            localContext = context;

            var contextStackList = new List<IScopeContext>();
            while (context != null)
            {
                contextStackList.Insert(0, context);
                context = context.Parent;
            }

            var lContextStack = new Stack<IScopeContext>(contextStackList);

            if (lContextStack.Count > 0 && dereferencePath!.Count > 0)
            {
                context = null;
                foreach (var part in dereferencePath)
                {
                    ISymbol? symbol = null;
                    foreach (var subContext in lContextStack)
                    {
                        symbol = (subContext as IDebugSymbolProvider)?.Symbols.FirstOrDefault(x => x.Name == part);
                        if (symbol != null)
                            break;
                    }

                    if (symbol is CobType symCobType)
                        context = symCobType.TagRecord;
                    else if (symbol is IScopeContext symScopeContext)
                        context = symScopeContext;
                    else if (symbol is Variable symVariable)
                        context = symVariable.Type.TagRecord;
                    else
                        break;
                }

                if (context != null)
                {
                    lContextStack = new Stack<IScopeContext>();
                    lContextStack.Push(context);
                }
            }

            contextStack = lContextStack;
            return true;
        }

        private IScopeContext? ResolveContextAtPosition(DocumentUri documentUri, Position position)
        {
            if (Artifact == null)
                return null;

            var preambleLines = 1; // TODO Really need to just get rid of the preamble...
            var path = documentUri.GetFileSystemPath();

            foreach (var x in Artifact.Functions)
            {
                if (x.Metadata == null)
                    continue;

                var startToken = x.Metadata.StartToken;
                var endToken = x.Metadata.EndToken;
                if (startToken.Filename == path
                &&  position.Line >= startToken.Line - preambleLines/* && position.Character >= startToken.Column*/
                &&  position.Line <= endToken.Line - preambleLines/* && position.Character <= endToken.Column*/)
                    return x;
            }

            foreach (var x in Artifact.Modules)
            {
                // TODO Modules can persist across multiple files...

                if (x.Metadata == null)
                    continue;

                var startToken = x.Metadata.StartToken;
                var endToken = x.Metadata.EndToken;
                if (startToken.Filename == path
                &&  position.Line >= startToken.Line - preambleLines/* && position.Character >= startToken.Column*/
                &&  position.Line <= endToken.Line - preambleLines/* && position.Character <= endToken.Column*/)
                    return x;
            }

            // TODO Resolve more contexts

            return Artifact.Modules.FirstOrDefault(x => x.IsRoot);
        }

        private bool ResolveExpressionAtPosition(
            string contents, Position position,
            out IReadOnlyList<string>? contextPath, out string? identifier
        )
        {
            // contents = "oh.wow.neat" -> contextPath = "oh.wow", identifier = "neat"
            // contents = "neat"        -> contextPath = "", identifier = "neat"

            // TODO Improve implementation
            // TODO Respect strings and comments

            var lines = contents.Split('\n');
            var line = lines.ElementAtOrDefault(position.Line);
            if (line == null)
            {
                contextPath = null;
                identifier = null;
                return false;
            }

            int i = Math.Max(0, position.Character - 1), j = i;
            while (i > 0)
            {
                var ch = line[i];
                if (!char.IsLetterOrDigit(ch) && ch != '_' && ch != '.')
                {
                    ++i;
                    break;
                }

                --i;
            }

            if (j < line.Length && line[j] == '.')
                ++j;
            while (j < line.Length)
            {
                var ch = line[j];
                if (!char.IsLetterOrDigit(ch) && ch != '_')
                {
                    break;
                }

                ++j;
            }

            if (j <= i)
            {
                contextPath = null;
                identifier = null;
                return false;
            }

            var contextPathSubstr = line.Substring(i, j - i);
            if (contextPathSubstr.Contains('.'))
            {
                var parts = contextPathSubstr.Split('.');
                contextPath = parts.SkipLast(1).ToList();
                identifier = parts[^1];
            }
            else
            {
                identifier = contextPathSubstr;
                contextPath = Array.Empty<string>();
            }

            return true;
        }

        public void Parse()
        {
            messages.Clear();

            ResolveEntrySourceFilePath();

            // TODO Implement support for single-file workspaces
            if (EntrySourceFilePath == null)
                return;

            try
            {
                var path = EntrySourceFilePath;
                var source = Program.PreambleSource + FileSystem.ReadAllText(path);
                var tokens = Tokenizer.Tokenize(source, path, messages);
                var ast = Parser.Parse(tokens, messages);
                Artifact = CodeGeneration.Compiler.Compile(ast, messages).Artifact;
            }
            catch (FatalParserException ex)
            {
                messages.Add(Message.UncaughtException0, Token.EndOfStream, Token.EndOfStream, ex.Message);
                Artifact = null;
            }
            catch (Exception ex)
            {
                messages.Add(Message.UncaughtException1, Token.EndOfStream, Token.EndOfStream, ex.Message, ex.StackTrace);
                Artifact = null;
            }

            DispatchDiagnostics();
        }

        private void DispatchDiagnostics()
        {
            var allDiagnostics = new Dictionary<string, List<Diagnostic>>();

            // ALL WORKSPACE DOCUMENTS
            foreach (var documentPath in FileSystem.GetOpenDocumentPaths())
            {
                var documentPathUri = new DocumentUri("file", null, documentPath, null, null);
                if (IsPathRootedInWorkspace(documentPathUri))
                {
                    allDiagnostics[documentPath] = new List<Diagnostic>();
                }
            }

            // DOCUMENTS WITH MESSAGES
            foreach (var message in messages)
            {
                if (!allDiagnostics.TryGetValue(message.StartToken.Filename, out var diagnostics))
                {
                    diagnostics = new List<Diagnostic>();
                    allDiagnostics[message.StartToken.Filename] = diagnostics;
                }

                var startLine = message.StartToken.Line;
                var startColumn = message.StartToken.Column;
                int endLine, endColumn;
                if (message.EndToken == null)
                {
                    endLine = startLine;
                    endColumn = startColumn + message.StartToken.Value.Length;
                }
                else
                {
                    endLine = message.EndToken.Line;
                    endColumn = message.EndToken.Column + message.EndToken.Value.Length;
                }

                if (message.StartToken.Filename == EntrySourceFilePath)
                {
                    startLine -= Program.PreambleLineCount - 1;
                    endLine -= Program.PreambleLineCount - 1;
                }

                startLine = Math.Max(startLine, 1);
                startColumn = Math.Max(endColumn, 1);
                endLine = Math.Max(endLine, 1);
                endColumn = Math.Max(endColumn, 1);

                diagnostics.Add(new Diagnostic
                {
                    Code = message.Definition.Id,
                    Message = message.Content,
                    Severity = message.Definition.Type switch
                    {
                        MessageType.Error => DiagnosticSeverity.Error,
                        MessageType.Warning => DiagnosticSeverity.Warning,
                        MessageType.Suggestion => DiagnosticSeverity.Hint,
                        _ => throw new ArgumentOutOfRangeException()
                    },
                    Range = new Range(startLine - 1, startColumn - 1, endLine - 1, endColumn - 1)
                });
            }

            // DISPATCH
            foreach (var diagnostics in allDiagnostics)
            {
                languageServer.Interface.TextDocument.PublishDiagnostics(new PublishDiagnosticsParams
                {
                    Uri = new DocumentUri("file", null, diagnostics.Key, null, null),
                    Diagnostics = diagnostics.Value
                });
            }
        }

        private void ResolveEntrySourceFilePath()
        {
            foreach (var path in Directory.GetFiles(RootDirectory, "*.cob", SearchOption.AllDirectories))
            {
                var content = FileSystem.ReadAllText(path);

                if (content.Contains("artifact"))
                {
                    EntrySourceFilePath = Path.GetFullPath(path);
                    break;
                }
            }
        }
    }
}
