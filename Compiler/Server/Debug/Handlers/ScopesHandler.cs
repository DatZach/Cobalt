using Compiler.Server.Debug.Services;
using OmniSharp.Extensions.DebugAdapter.Protocol.Models;
using OmniSharp.Extensions.DebugAdapter.Protocol.Requests;

namespace Compiler.Server.Debug.Handlers
{
    internal sealed class ScopesHandler : ScopesHandlerBase
    {
        private readonly DebuggerService debuggerService;

        public ScopesHandler(DebuggerService debuggerService)
        {
            this.debuggerService = debuggerService;
        }

        public override Task<ScopesResponse> Handle(ScopesArguments request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new ScopesResponse
            {
                Scopes = new Container<Scope>(
                    debuggerService.ResolveVariableScopes()
                )
            });
        }
    }
}