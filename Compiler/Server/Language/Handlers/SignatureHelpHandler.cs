using Compiler.Server.Language.Services;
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
            return Task.FromResult<SignatureHelp?>(new SignatureHelp
            {
                ActiveSignature = 0,
                ActiveParameter = 0,
                Signatures = new Container<SignatureInformation>(
                    new SignatureInformation
                    {
                        Label = "function Add(int x, int y) int",
                        ActiveParameter = 1,
                        Documentation = new MarkupContent
                        {
                            Kind = MarkupKind.Markdown,
                            Value = "Some documentation"
                        },
                        Parameters = new Container<ParameterInformation>(
                            new ParameterInformation
                            {
                                Label = new ParameterInformationLabel("x"),
                                Documentation = new MarkupContent
                                {
                                    Kind = MarkupKind.Markdown,
                                    Value = "Number 1"
                                }
                            },
                            new ParameterInformation
                            {
                                Label = new ParameterInformationLabel("y"),
                                Documentation = new MarkupContent
                                {
                                    Kind = MarkupKind.Markdown,
                                    Value = "Number 2"
                                }
                            }
                        )
                    })
            });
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