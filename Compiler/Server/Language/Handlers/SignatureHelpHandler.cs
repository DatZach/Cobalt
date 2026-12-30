using Compiler.CodeGeneration;
using Compiler.CodeGeneration.Artifacts;
using Compiler.Server.Language.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;

namespace Compiler.Server.Language.Handlers
{
    internal sealed class SignatureHelpHandler : SignatureHelpHandlerBase
    {
        private readonly CompilerService compilerService;
        private readonly ILanguageServerConfiguration config;
        private readonly ILanguageServerFacade facade;

        public SignatureHelpHandler(
            CompilerService compilerService,
            ILanguageServerConfiguration config,
            ILanguageServerFacade facade
        )
        {
            this.compilerService = compilerService;
            this.config = config;
            this.facade = facade;
        }

        public override Task<SignatureHelp?> Handle(SignatureHelpParams request, CancellationToken cancellationToken)
        {
            // RESOLVE WORKSPACE
            var workspace = compilerService.ResolveWorkspaceForDocumentUri(request.TextDocument.Uri);
            if (workspace == null)
                return Task.FromResult<SignatureHelp?>(null);

            // RESOLVE CONTEXT
            if (!ResolveFunctionCallPosition(request.TextDocument.Uri, request.Position,
                                             out var callPosition, out var parameterOffset))
                return Task.FromResult<SignatureHelp?>(null);

            if (!workspace.ResolveContext(request.TextDocument.Uri, callPosition,
                                          out _, out var identifier, out var contextStack, out _))
                return Task.FromResult<SignatureHelp?>(null);

            // RESOLVE SYMBOL
            ISymbol? symbol = null;
            foreach (var subContext in contextStack!)
            {
                if (subContext is Module module)
                    symbol = module.FindFunctionCandidates(identifier!);
                else if (subContext is RecordType recordType)
                    symbol = recordType.FindFunctionCandidates(identifier!);

                if (symbol != null)
                    break;
            }

            var functions = new List<Function>();
            if (symbol is Function symbolFunction)
                functions.Add(symbolFunction);
            else if (symbol is FunctionCandidates && symbol is IDebugSymbolProvider symbolProvider)
                functions.AddRange(symbolProvider.Symbols.OfType<Function>());
            else
                return Task.FromResult<SignatureHelp?>(null);

            // BUILD SIGNATURE HELP
            var signatures = new List<SignatureInformation>();
            foreach (var function in functions)
            {
                var metaComment = function.Metadata?.Comment;

                signatures.Add(new SignatureInformation
                {
                    Label = function.ToString(),
                    ActiveParameter = parameterOffset,
                    Documentation = !string.IsNullOrWhiteSpace(metaComment?.Description) ? new MarkupContent
                    {
                        Kind = MarkupKind.Markdown,
                        Value = metaComment.Description
                    } : null,
                    Parameters = new Container<ParameterInformation>(
                        function.Parameters.Select(x => new ParameterInformation
                        {
                            Label = $"{x.Type} {x.Name}",
                            Documentation = metaComment != null && metaComment.Parameters != null && metaComment.Parameters.TryGetValue(x.Name, out var parameter) ? new MarkupContent
                            {
                                Kind = MarkupKind.Markdown,
                                Value = parameter
                            } : null
                        })
                    )
                });
            }

            return Task.FromResult<SignatureHelp?>(new SignatureHelp
            {
                ActiveSignature = request.Context.ActiveSignatureHelp?.ActiveSignature ?? 0,
                Signatures = new Container<SignatureInformation>(signatures)
            });
        }

        private static bool ResolveFunctionCallPosition(DocumentUri documentUri, Position position,
                                                        out Position callPosition, out int parameterOffset)
        {
            var contents = FileSystem.ReadAllText(documentUri.GetFileSystemPath());
            var lines = contents.Split('\n');

            var braceStack = 1;
            var inString = false;
            var parameterOffsetIndex = 0;
            var lineIdx = position.Line;
            var columnIdx = Math.Max(0, position.Character - 1);
            while (lineIdx >= 0)
            {
                var line = lines[lineIdx];
                for (; columnIdx > 0; --columnIdx)
                {
                    var ch = line[columnIdx];
                    if (ch == '"')
                        inString = !inString;

                    if (inString)
                        continue;

                    if (ch == '(')
                        --braceStack;
                    else if (ch == ')')
                        ++braceStack;
                    else if (ch == ',' && braceStack == 1)
                        ++parameterOffsetIndex;

                    if (braceStack == 0)
                    {
                        callPosition = new Position(lineIdx, columnIdx - 1);
                        parameterOffset = parameterOffsetIndex;
                        return true;
                    }
                }

                --lineIdx;
            }

            callPosition = new Position();
            parameterOffset = -1;

            return false;
        }

        protected override SignatureHelpRegistrationOptions CreateRegistrationOptions(
            SignatureHelpCapability capability,
            ClientCapabilities clientCapabilities
        )
        {
            return new SignatureHelpRegistrationOptions
            {
                DocumentSelector = new TextDocumentSelector(
                    new TextDocumentFilter { Pattern = CobLanguageServer.GlobPattern }
                ),
                TriggerCharacters = new Container<string>("(", ","),
                RetriggerCharacters = new Container<string>("(", ","),
                WorkDoneProgress = false
            };
        }
    }
}