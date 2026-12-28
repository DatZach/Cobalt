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
            if (!workspace.ResolveContext(request.TextDocument.Uri, request.Position,
                    out _, out var identifier, out var contextStack, out _))
                return Task.FromResult<LocationOrLocationLinks?>(null);

            // RESOLVE LINKS
            var links = new List<LocationOrLocationLink>();

            foreach (var subContext in contextStack!.OfType<IDebugSymbolProvider>())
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