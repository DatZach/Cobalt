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
                    .WithHandler<CompletionHandler>()
                    .OnInitialized(LanguageServer_OnInitialized);
            });

            // TODO Rename a Text Document
            // TODO Full Document Sync

            // TODO Go to Definition
            // TODO Find References
            // TODO Hover
            // TODO Semantic Tokens
            // TODO Code Completion
            // TODO Pull / Publish Diagnostics, Refresh
            // TODO Rename
            // TODO Workspace Symbols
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

    //internal sealed class A : DidRenameFilesHandlerBase
    //{
    //    public override Task<Unit> Handle(DidRenameFilesParams request, CancellationToken cancellationToken)
    //    {
    //        throw new NotImplementedException();
    //    }

    //    protected override DidRenameFilesRegistrationOptions CreateRegistrationOptions(
    //        FileOperationsWorkspaceClientCapabilities capability,
    //        ClientCapabilities clientCapabilities
    //    )
    //    {
    //        return new DidRenameFilesRegistrationOptions
    //        {
    //            Filters = new Container<FileOperationFilter>(new FileOperationFilter
    //            {
    //                Pattern = new FileOperationPattern { }
    //            })
    //        };
    //    }
    //}
}
