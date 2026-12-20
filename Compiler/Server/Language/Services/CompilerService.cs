using Compiler.Ast;
using Compiler.CodeGeneration.Artifacts;
using Compiler.Lexer;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using System.Collections.Concurrent;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using MessageType = Compiler.Ast.MessageType;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Compiler.Server.Language.Services
{
    internal sealed class CompilerService
    {
        //public IReadOnlyDictionary<DocumentUri, Workspace> Workspaces => workspaces;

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

        // TODO Changes to any Document recompiles a single root (debounced), the resulting ASTs, and Tokens per
        //      file are cached for later use. The workspace Artifact is cached too. Then DispatchDiagnostics
        //      dispatches for the whole workspace. Single files (not associated with a larger codebase) are
        //      associated with a workspace with 1 file (themselves).
        //      The new functions ParseWorkspace(DocumentUri entryUri) and
        //      ResolveWorkspaceEntryFileViaDependencyUri(DocumentUri fileUri) replace ParseSingle() and call DispatchMessages()
        //      CompilerService tracks open workspaces and their containing files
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

                // HACK TODO Not always true...
                //if (message.StartToken.Filename == Program.Config.EntrySourceFilePath)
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
