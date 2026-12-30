using Compiler.CodeGeneration;
using Compiler.CodeGeneration.Artifacts;
using Compiler.Server.Language.Services;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using System.Text;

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
            // RESOLVE WORKSPACE
            var workspace = compilerService.ResolveWorkspaceForDocumentUri(request.TextDocument.Uri);
            if (workspace == null)
                return Task.FromResult<Hover?>(null);

            // RESOLVE CONTEXT
            if (!workspace.ResolveContext(request.TextDocument.Uri, request.Position,
                                          out _, out var identifier, out var contextStack, out _))
                return Task.FromResult<Hover?>(null);

            // BUILD HOVER TOOLTIP
            var sb = new StringBuilder();

            bool isFirst = true;
            foreach (var subContext in contextStack!)
            {
                if (subContext is not IDebugSymbolProvider debugSymbolProvider)
                    continue;

                foreach (var symbol in debugSymbolProvider.Symbols)
                {
                    if (symbol.Name != identifier)
                        continue;

                    BuildSymbolDetailContents(sb, symbol, isFirst);

                    isFirst = false;
                }
            }

            var result = sb.ToString();

            return Task.FromResult(string.IsNullOrEmpty(result) ? null : new Hover
            {
                Contents = new MarkedStringsOrMarkupContent(new MarkupContent
                {
                    Kind = MarkupKind.Markdown,
                    Value = result
                })
            });
        }

        public static void BuildSymbolDetailContents(StringBuilder sb, ISymbol symbol, bool includeMetaComment)
        {
            if (symbol is Function function)
                BuildFunctionHoverContents(sb, function, includeMetaComment);
            else if (symbol is FunctionCandidates functionCandidates)
                BuildFunctionCandidatesHoverContents(sb, functionCandidates);
            else if (symbol is RecordType recordType)
                BuildRecordTypeHoverContents(sb, recordType);
            else if (symbol is Module module)
                BuildModuleHoverContents(sb, module);
            else if (symbol is EnumRefinement.Member member)
                BuildEnumRefinementMemberHoverContents(sb, member);
            else if (symbol is Variable variable)
                BuildVariableHoverContents(sb, variable);
            else if (symbol is CobType cobType)
                BuildCobTypeHoverContents(sb, cobType);
        }

        private static void BuildFunctionHoverContents(StringBuilder sb, Function function, bool includeMetaComment)
        {
            var metaComment = function.Metadata?.Comment;

            sb.AppendLine("```cobalt");
            sb.AppendLine(function.ToString());
            sb.AppendLine("```");

            if (metaComment == null || !includeMetaComment)
                return;

            if (!string.IsNullOrEmpty(metaComment.Description))
            {
                sb.AppendLine();
                sb.AppendLine(metaComment.Description.ReplaceLineEndings("\n\n"));
            }

            if (metaComment.Parameters != null && metaComment.Parameters.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("---");
                sb.AppendLine("| | |");
                sb.AppendLine("|-|-|");

                foreach (var parameter in function.Parameters)
                {
                    var parameterDescription = metaComment.Parameters.GetValueOrDefault(parameter.Name, "");
                    sb.AppendLine($"|`{parameter.Name}`|{parameterDescription}|");
                }

                sb.AppendLine();
            }

            if (!string.IsNullOrEmpty(metaComment.Return))
            {
                sb.AppendLine();
                sb.AppendLine("---");
                sb.AppendLine("Returns: " + metaComment.Return);
            }

            if (metaComment.IsDeprecated)
            {
                sb.AppendLine();
                sb.AppendLine("---");
                sb.AppendLine("*Deprecated! Usage of this symbol is discouraged!*");
            }
        }

        private static void BuildFunctionCandidatesHoverContents(StringBuilder sb, FunctionCandidates functionCandidates)
        {
            if (functionCandidates is not IDebugSymbolProvider debugSymbolProvider)
                return;

            foreach (var symbol in debugSymbolProvider.Symbols)
            {
                var function = (Function)symbol;

                BuildFunctionHoverContents(sb, function, false);
            }
        }

        private static void BuildRecordTypeHoverContents(StringBuilder sb, RecordType recordType)
        {
            sb.AppendLine("```cobalt");
            sb.Append(recordType);
            sb.AppendLine(recordType.Type == eRecordType.Tuple ? " ( )" : " { }");
            sb.AppendLine("```");
        }

        private static void BuildModuleHoverContents(StringBuilder sb, Module module)
        {
            sb.AppendLine("```cobalt");
            sb.Append("namespace ");
            sb.AppendLine(module.Name);
            sb.AppendLine("```");
        }

        private static void BuildEnumRefinementMemberHoverContents(StringBuilder sb, EnumRefinement.Member member)
        {
            sb.AppendLine("```cobalt");
            sb.Append("namespace ");
            sb.Append(member.Name);
            sb.Append(" = ");
            sb.Append(member.Value);
            sb.AppendLine("```");
        }

        private static void BuildVariableHoverContents(StringBuilder sb, Variable variable)
        {
            sb.AppendLine("```cobalt");
            sb.AppendLine($"{variable.Type} {variable.Name}");
            sb.AppendLine("```");
        }

        private static void BuildCobTypeHoverContents(StringBuilder sb, CobType cobType)
        {
            var lhsTypeName = cobType.Name;
            var rhsTypeName = ToPrettyString(cobType);
            
            sb.AppendLine("```cobalt");
            sb.AppendLine($"type {lhsTypeName} = {rhsTypeName}");
            sb.AppendLine("```");

            return;

            static string ToPrettyString(CobType? cobType)
            {
                if (cobType == null)
                    return "(null)";
                else if (cobType.Type == eCobType.Record && cobType.TagRecord != null)
                    return cobType.TagRecord.Type == eRecordType.Tuple ? "( /* ... */ )" : "{ /* ... */ }";
                else if (cobType == eCobType.Distinct)
                {
                    var result = cobType.Parent?.Name ?? ToPrettyString(cobType.Parent);
                    if (cobType.Refinement != null)
                        result += " : ...";
                    return result;
                }
                else
                    return cobType.ToString();
            }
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