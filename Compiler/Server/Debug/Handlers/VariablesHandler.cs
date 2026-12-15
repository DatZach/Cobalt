using Compiler.Server.Debug.Services;
using OmniSharp.Extensions.DebugAdapter.Protocol.Models;
using OmniSharp.Extensions.DebugAdapter.Protocol.Requests;

namespace Compiler.Server.Debug.Handlers
{
    internal sealed class VariablesHandler : VariablesHandlerBase
    {
        private readonly DebuggerService debuggerService;

        public VariablesHandler(DebuggerService debuggerService)
        {
            this.debuggerService = debuggerService;
        }

        public override Task<VariablesResponse> Handle(VariablesArguments request, CancellationToken cancellationToken)
        {
            var variables = debuggerService.ResolveVariables();
            IReadOnlyList<Variable> filtered = variables.Where(x => x.IndexedVariables == request.VariablesReference)
                                                        .ToList();
            if (filtered.Count == 0)
                filtered = variables.Where(x => x.IndexedVariables == null).ToList();

            return Task.FromResult(new VariablesResponse
            {
                Variables = new Container<Variable>(filtered)
            });
        }
    }
}