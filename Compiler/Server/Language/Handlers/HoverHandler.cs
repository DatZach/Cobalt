using Compiler.Server.Language.Services;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;

namespace Compiler.Server.Language.Handlers
{
    internal sealed class HoverHandler : HoverHandlerBase
    {
        private readonly CompilerService compilerService;
        private readonly ILanguageServerConfiguration config;
        private readonly ILanguageServerFacade facade;

        public HoverHandler(
            CompilerService compilerService,
            ILanguageServerConfiguration config,
            ILanguageServerFacade facade
        )
        {
            this.compilerService = compilerService;
            this.config = config;
            this.facade = facade;
        }

        public override Task<Hover?> Handle(HoverParams request, CancellationToken cancellationToken)
        {
            var workspace = compilerService.ResolveWorkspaceForDocumentUri(request.TextDocument.Uri);
            var artifact = workspace?.Artifact;

            var contents = FileSystem.ReadAllText(request.TextDocument.Uri.GetFileSystemPath());
            var identifier = ResolveIdentifierAtPosition(contents, request.Position);
            
            if (artifact == null || identifier == null)
                return Task.FromResult<Hover?>(null);

            var function = artifact.Functions.FirstOrDefault(x => x.Name == identifier);
            if (function != null)
            {
                return Task.FromResult(new Hover
                {
                    Contents = new MarkedStringsOrMarkupContent(new MarkupContent
                    {
                        Kind = MarkupKind.Markdown,
                        Value = "```cobalt\r\n" +
                                function.ToString() + "\r\n" +
                                "```"
                    })
                })!;
            }

            return Task.FromResult<Hover?>(null);
        }

        private static string? ResolveIdentifierAtPosition(string contents, Position position)
        {
            // TODO Improve implementation
            var lines = contents.Split('\n');
            var line = lines.ElementAtOrDefault(position.Line);
            if (line == null)
                return null;

            int i = position.Character, j = i;
            while (i > 0)
            {
                if (!char.IsLetterOrDigit(line[i]) && line[i] != '_')
                {
                    ++i;
                    break;
                }

                --i;
            }

            while (j < line.Length)
            {
                if (!char.IsLetterOrDigit(line[j]) && line[j] != '_')
                {
                    break;
                }

                ++j;
            }

            if (j <= i)
                return null;

            return line.Substring(i, j - i);
        }

        protected override HoverRegistrationOptions CreateRegistrationOptions(HoverCapability capability, ClientCapabilities clientCapabilities)
        {
            return new HoverRegistrationOptions
            {
                DocumentSelector = new TextDocumentSelector(
                    new TextDocumentFilter { Pattern = CobLanguageServer.GlobPattern }
                ),
                WorkDoneProgress = false
            };
        }
    }
}