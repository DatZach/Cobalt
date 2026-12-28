using Compiler.CodeGeneration.Artifacts;
using Compiler.Server.Language.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Protocol.Workspace;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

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
            var result = new List<WorkspaceSymbol>();

            foreach (var workspace in compilerService.ResolveWorkspaces())
            {
                var artifact = workspace.Artifact;
                if (artifact == null)
                    continue;

                foreach (var recordType in artifact.RecordTypes)
                {
                    if (recordType is not IDebugSymbolProvider debugSymbolProvider)
                        continue;

                    var metadata = debugSymbolProvider.Metadata;
                    if (metadata == null)
                        continue;

                    result.Add(new WorkspaceSymbol
                    {
                        Name = recordType.ToString(),
                        Kind = SymbolKind.Function,
                        ContainerName = recordType.Parent.ToString(),
                        Location = new LocationOrFileLocation(new Location
                        {
                            Uri = new DocumentUri("file", null, metadata.StartToken.Filename, null, null),
                            Range = new Range(metadata.StartToken.Line, metadata.StartToken.Column, metadata.StartToken.Line, metadata.StartToken.Column + metadata.StartToken.Value.Length)
                        })
                    });
                }

                foreach (var function in artifact.Functions)
                {
                    var metadata = function.Metadata;
                    if (metadata == null)
                        continue;

                    result.Add(new WorkspaceSymbol
                    {
                        Name = function.Name,
                        Kind = SymbolKind.Function,
                        ContainerName = function.Parent.ToString(),
                        Location = new LocationOrFileLocation(new Location
                        {
                            Uri = new DocumentUri("file", null, metadata.StartToken.Filename, null, null),
                            Range = new Range(metadata.StartToken.Line, metadata.StartToken.Column, metadata.StartToken.Line, metadata.StartToken.Column + metadata.StartToken.Value.Length)
                        })
                    });
                }
                
                // TODO
                //foreach (var type in artifact.Types)
                //{
                //    if (type is not IDebugSymbolProvider debugSymbolProvider)
                //        continue;

                //    var metadata = debugSymbolProvider.Metadata;
                //    if (metadata == null)
                //        continue;

                //    result.Add(new WorkspaceSymbol
                //    {
                //        Name = type.Name,
                //        Kind = SymbolKind.Function,
                //        ContainerName = type.Parent.ToString(),
                //        Location = new LocationOrFileLocation(new Location
                //        {
                //            Uri = new DocumentUri("file", null, metadata.StartToken.Filename, null, null),
                //            Range = new Range(metadata.StartToken.Line, metadata.StartToken.Column, metadata.StartToken.Line, metadata.StartToken.Column + metadata.StartToken.Value.Length)
                //        })
                //    });
                //}
            }

            return Task.FromResult<Container<WorkspaceSymbol>?>(result);
        }

        protected override WorkspaceSymbolRegistrationOptions CreateRegistrationOptions(
            WorkspaceSymbolCapability capability,
            ClientCapabilities clientCapabilities
        )
        {
            return new WorkspaceSymbolRegistrationOptions
            {
                ResolveProvider = false,
                WorkDoneProgress = false
            };
        }
    }
}