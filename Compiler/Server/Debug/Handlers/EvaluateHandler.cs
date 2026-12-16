using Compiler.CodeGeneration.Artifacts;
using Compiler.Server.Debug.Services;
using OmniSharp.Extensions.DebugAdapter.Protocol.Requests;

namespace Compiler.Server.Debug.Handlers
{
    internal sealed class EvaluateHandler : EvaluateHandlerBase
    {
        private readonly DebuggerService debuggerService;

        public EvaluateHandler(DebuggerService debuggerService)
        {
            this.debuggerService = debuggerService;
        }

        public override Task<EvaluateResponse> Handle(EvaluateArguments request, CancellationToken cancellationToken)
        {
            try
            {
                var result = debuggerService.Evaluate(request.Expression, (int)request.FrameId.GetValueOrDefault(0));

                long variablesReference;
                if (result != null && result.Type == eCobType.Record)
                {
                    var variables = debuggerService.ResolveVariables();
                    variablesReference =
                        variables.FirstOrDefault(x => x.Name == request.Expression)?.VariablesReference ?? -1;
                }
                else
                    variablesReference = 0;

                return Task.FromResult(new EvaluateResponse
                {
                    Result = result?.ToValueString() ?? "(null)",
                    Type = result?.Type.ToString(),
                    VariablesReference = variablesReference
                });
            }
            catch (Exception ex)
            {
                return Task.FromResult(new EvaluateResponse
                {
                    Result = ex.Message
                });
            }
        }
    }
}