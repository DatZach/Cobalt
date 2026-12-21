using Compiler.Server.Language.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;

namespace Compiler.Server.Language.Handlers
{
    internal sealed class WorkspaceSymbolsHandler : WorkspaceSymbolsHandlerBase
    {
        private readonly CompilerService compilerService;
        private readonly ILanguageServerConfiguration config;
        private readonly ILanguageServerFacade facade;

        public WorkspaceSymbolsHandler(
            CompilerService compilerService,
            ILanguageServerConfiguration config,
            ILanguageServerFacade facade
        )
        {
            this.compilerService = compilerService;
            this.config = config;
            this.facade = facade;
        }

        public override Task<Container<WorkspaceSymbol>?> Handle(WorkspaceSymbolParams request, CancellationToken cancellationToken)
        {
            throw new NotImplementedException();
        }

        protected override WorkspaceSymbolRegistrationOptions CreateRegistrationOptions(
            WorkspaceSymbolCapability capability,
            ClientCapabilities clientCapabilities
        )
        {
            return new WorkspaceSymbolRegistrationOptions
            {
                ResolveProvider = true,
                WorkDoneProgress = false
            };
        }
    }
}