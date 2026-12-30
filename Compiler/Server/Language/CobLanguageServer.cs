using Compiler.Server.Language.Handlers;
using Compiler.Server.Language.Services;
using Microsoft.Extensions.DependencyInjection;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Server;

namespace Compiler.Server.Language
{
    internal sealed class CobLanguageServer
    {
        public const string Extension = "cob";
        public const string GlobPattern = $"**/*.{Extension}";

        public ILanguageServer Interface => server;

        private readonly LanguageServer server;

        public CobLanguageServer(Stream inputStream, Stream outputStream)
        {
            server = LanguageServer.Create(options =>
            {
                options
                    .WithContentModifiedSupport(false)
                    .WithInput(inputStream)
                    .WithOutput(outputStream)
                    .WithServices(services => services.AddSingleton(_ => new CompilerService(this)))
                    .WithHandler<DidChangeWorkspaceFoldersHandle>()
                    .WithHandler<TextDocumentHandler>()
                    .WithHandler<DefinitionHandler>()
                    .WithHandler<CompletionHandler>()
                    .WithHandler<HoverHandler>()
                    .WithHandler<SemanticTokensHandler>()
                    .WithHandler<SignatureHelpHandler>()
                    .WithHandler<WorkspaceSymbolsHandler>()
                    .OnInitialized(LanguageServer_OnInitialized);
            });
        }

        public Task Initialize()
        {
            return server.Initialize(CancellationToken.None);
        }

        public void Shutdown(int exitCode)
        {
            Environment.ExitCode = exitCode;
            server.ForcefulShutdown();
        }

        public Task WaitForExitAsync()
        {
            return server.WaitForExit;
        }

        private Task LanguageServer_OnInitialized(ILanguageServer languageServer, InitializeParams request, InitializeResult response, CancellationToken cancellationtoken)
        {
            var compilerService = languageServer.GetService<CompilerService>()!;

            compilerService.Initialize();

            if (!ReferenceEquals(request.WorkspaceFolders, null))
            {
                foreach (var x in request.WorkspaceFolders)
                    compilerService.OpenWorkspace(x.Uri);
            }

            return Task.CompletedTask;
        }
    }
}
