using System.Text;
using Compiler.CodeGeneration;
using Compiler.CodeGeneration.Artifacts;
using Compiler.Server.Language.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;

namespace Compiler.Server.Language.Handlers
{
    internal sealed class CompletionHandler : CompletionHandlerBase
    {
        private readonly CompilerService compilerService;
        private readonly ILanguageServerConfiguration config;
        private readonly ILanguageServerFacade facade;

        public CompletionHandler(
            CompilerService compilerService,
            ILanguageServerConfiguration config,
            ILanguageServerFacade facade
        )
        {
            this.compilerService = compilerService;
            this.config = config;
            this.facade = facade;
        }

        public override Task<CompletionList> Handle(CompletionParams request, CancellationToken cancellationToken)
        {
            // RESOLVE WORKSPACE
            var workspace = compilerService.ResolveWorkspaceForDocumentUri(request.TextDocument.Uri);
            if (workspace == null || workspace.Artifact == null)
                return Task.FromResult(CompletionList.From());

            // RESOLVE HOVER EXPRESSION
            if (!workspace.ResolveContext(request.TextDocument.Uri, request.Position,
                    out var dereferencePath, out _, out var contextStack, out var localContext))
                return Task.FromResult(CompletionList.From());

            var items = new List<CompletionItem>();

            var ctx = contextStack?.FirstOrDefault();
            while (ctx != null)
            {
                if (ctx is IDebugSymbolProvider provider)
                {
                    items.AddRange(provider.Symbols.Where(x => !x.Name.StartsWith('$') && x.IsVisibleTo(localContext!)).Select(x =>
                    {
                        string details;
                        try
                        {
                            var sb = new StringBuilder();
                            HoverHandler.BuildSymbolDetailContents(sb, x, true);
                            details = sb.ToString();
                        }
                        catch { details = ""; }

                        return new CompletionItem
                        {
                            Label = x.Name!,
                            Kind = x switch
                            {
                                Variable y => y.Mutable ? CompletionItemKind.Variable : CompletionItemKind.Constant,
                                Function => CompletionItemKind.Function,
                                RecordType => CompletionItemKind.Class,
                                Module => CompletionItemKind.Module,
                                _ => CompletionItemKind.Unit
                            },
                            InsertText = x.Name,
                            InsertTextFormat = InsertTextFormat.PlainText,
                            InsertTextMode = InsertTextMode.AdjustIndentation,
                            Documentation = new StringOrMarkupContent(new MarkupContent
                            {
                                Kind = MarkupKind.Markdown,
                                Value = details
                            })
                        };
                    }));
                }

                if (dereferencePath != null && dereferencePath.Count > 0)
                    break;

                ctx = ctx.Parent;
            }

            return Task.FromResult(new CompletionList(items));
        }

        public override Task<CompletionItem> Handle(CompletionItem request, CancellationToken cancellationToken)
        {
            return Task.FromResult(request);
        }

        protected override CompletionRegistrationOptions CreateRegistrationOptions(
            CompletionCapability capability,
            ClientCapabilities clientCapabilities
        ) {
            return new CompletionRegistrationOptions
            {
                DocumentSelector = new TextDocumentSelector(
                    new TextDocumentFilter { Pattern = CobLanguageServer.GlobPattern }
                ),
                TriggerCharacters = new Container<string>("(", ",", ".", "=", " ")
            };
        }
    }
}
