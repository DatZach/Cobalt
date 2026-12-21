using Compiler.Server.Language.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;

namespace Compiler.Server.Language.Handlers
{
    internal sealed class ReferencesHandler : ReferencesHandlerBase
    {
        private readonly CompilerService compilerService;
        private readonly ILanguageServerConfiguration config;
        private readonly ILanguageServerFacade facade;

        public ReferencesHandler(
            CompilerService compilerService,
            ILanguageServerConfiguration config,
            ILanguageServerFacade facade
        )
        {
            this.compilerService = compilerService;
            this.config = config;
            this.facade = facade;
        }

        public override Task<LocationContainer?> Handle(ReferenceParams request, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }

        protected override ReferenceRegistrationOptions CreateRegistrationOptions(
            ReferenceCapability capability,
            ClientCapabilities clientCapabilities
        )
        {
            return new ReferenceRegistrationOptions
            {
                DocumentSelector = new TextDocumentSelector(
                    new TextDocumentFilter { Pattern = CobLanguageServer.GlobPattern }
                ),
                WorkDoneProgress = false
            };
        }
    }
}