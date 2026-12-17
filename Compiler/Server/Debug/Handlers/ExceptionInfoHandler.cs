using Compiler.Server.Debug.Services;
using OmniSharp.Extensions.DebugAdapter.Protocol.Models;
using OmniSharp.Extensions.DebugAdapter.Protocol.Requests;

namespace Compiler.Server.Debug.Handlers
{
    internal sealed class ExceptionInfoHandler : ExceptionInfoHandlerBase
    {
        private readonly DebuggerService debuggerService;

        public ExceptionInfoHandler(DebuggerService debuggerService)
        {
            this.debuggerService = debuggerService;
        }

        public override Task<ExceptionInfoResponse> Handle(ExceptionInfoArguments request, CancellationToken cancellationToken)
        {
            if (debuggerService.LastError == null)
                throw new InvalidOperationException();

            var result = Task.FromResult(new ExceptionInfoResponse
            {
                ExceptionId = "", // TODO ???
                Description = debuggerService.LastError.Message,
                BreakMode = ExceptionBreakMode.UserUnhandled,
                Details = debuggerService.LastError
            });

            debuggerService.ClearException();

            return result;
        }
    }

    internal sealed class SetExceptionBreakpointsHandler : SetExceptionBreakpointsHandlerBase
    {
        private readonly DebuggerService debuggerService;

        public SetExceptionBreakpointsHandler(DebuggerService debuggerService)
        {
            this.debuggerService = debuggerService;
        }

        public override Task<SetExceptionBreakpointsResponse> Handle(SetExceptionBreakpointsArguments request, CancellationToken cancellationToken)
        {
            var filters = new List<string>();
            if (!request.Filters.Contains("$UncaughtErrors"))
                filters.Add("*");

            debuggerService.SetExceptionFilters(filters);

            return Task.FromResult(new SetExceptionBreakpointsResponse());
        }
    }
}