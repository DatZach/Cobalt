using Compiler.CodeGeneration;
using Compiler.CodeGeneration.Artifacts;
using Compiler.Server.Language.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Compiler.Server.Language.Handlers
{
    internal sealed class DefinitionHandler : DefinitionHandlerBase
    {
        private readonly CompilerService compilerService;
        private readonly ILanguageServerConfiguration config;
        private readonly ILanguageServerFacade facade;

        public DefinitionHandler(
            CompilerService compilerService,
            ILanguageServerConfiguration config,
            ILanguageServerFacade facade
        )
        {
            this.compilerService = compilerService;
            this.config = config;
            this.facade = facade;
        }

        public override Task<LocationOrLocationLinks?> Handle(DefinitionParams request, CancellationToken cancellationToken)
        {
            // RESOLVE WORKSPACE
            var workspace = compilerService.ResolveWorkspaceForDocumentUri(request.TextDocument.Uri);
            if (workspace == null)
                return Task.FromResult<LocationOrLocationLinks?>(null);

            // RESOLVE HOVER EXPRESSION
            var contents = FileSystem.ReadAllText(request.TextDocument.Uri.GetFileSystemPath());
            if (!ResolveExpressionAtPosition(contents, request.Position, out var contextPath, out var identifier)
            ||  string.IsNullOrWhiteSpace(identifier))
                return Task.FromResult<LocationOrLocationLinks?>(null);

            // RESOLVE SCOPE OF TERMINAL IDENTIFIER
            var context = ResolveContextAtPosition(workspace, request.TextDocument.Uri, request.Position);

            var contextStackList = new List<IScopeContext>();
            while (context != null)
            {
                contextStackList.Insert(0, context);
                context = context.Parent;
            }

            var contextStack = new Stack<IScopeContext>(contextStackList);

            if (contextStack.Count > 0 && contextPath!.Count > 0)
            {
                context = null;
                foreach (var part in contextPath)
                {
                    ISymbol? symbol = null;
                    foreach (var subContext in contextStack)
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
                    contextStack = new Stack<IScopeContext>();
                    contextStack.Push(context);
                }
            }

            // RESOLVE LINKS
            var links = new List<LocationOrLocationLink>();

            foreach (var subContext in contextStack.OfType<IDebugSymbolProvider>())
            {
                foreach (var symbol in subContext.Symbols)
                {
                    if (symbol.Name != identifier
                    ||  symbol is not IDebugSymbolProvider debugSymbolProvider)
                        continue;

                    var metadata = debugSymbolProvider.Metadata;
                    if (metadata == null)
                        continue;

                    links.Add(new LocationLink
                    {
                        TargetUri = new DocumentUri("file", null, metadata.StartToken.Filename, null, null),
                        TargetRange = new Range(metadata.StartToken.Line, metadata.StartToken.Column, metadata.StartToken.Line, metadata.StartToken.Column + metadata.StartToken.Value.Length),
                        TargetSelectionRange = new Range(metadata.StartToken.Line, metadata.StartToken.Column, metadata.StartToken.Line, metadata.StartToken.Column + metadata.StartToken.Value.Length),
                    });
                }
                
            }

            return Task.FromResult<LocationOrLocationLinks?>(new LocationOrLocationLinks(links));
            //return Task.FromResult<LocationOrLocationLinks?>(null);
        }

        // TODO Move this into Workspace
        private static IScopeContext? ResolveContextAtPosition(Workspace workspace, DocumentUri documentUri, Position position)
        {
            if (workspace.Artifact == null)
                return null;

            var preambleLines = 1; // TODO Really need to just get rid of the preamble...
            var path = documentUri.GetFileSystemPath();

            foreach (var x in workspace.Artifact.Functions)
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

            foreach (var x in workspace.Artifact.Modules)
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

            return workspace.Artifact.Modules.FirstOrDefault(x => x.IsRoot);
        }

        // TODO Move this into Workspace
        private static bool ResolveExpressionAtPosition(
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

            int i = position.Character, j = i;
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

        protected override DefinitionRegistrationOptions CreateRegistrationOptions(
            DefinitionCapability capability,
            ClientCapabilities clientCapabilities
        )
        {
            return new DefinitionRegistrationOptions
            {
                DocumentSelector = new TextDocumentSelector(
                    new TextDocumentFilter { Pattern = CobLanguageServer.GlobPattern }
                ),
                WorkDoneProgress = false
            };
        }
    }
}