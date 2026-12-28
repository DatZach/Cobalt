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

            // RESOLVE HOVER EXPRESSION
            var contents = FileSystem.ReadAllText(request.TextDocument.Uri.GetFileSystemPath());
            if (!ResolveExpressionAtPosition(contents, request.Position, out var contextPath, out var identifier))
                return Task.FromResult<Hover?>(null);

            // RESOLVE SCOPE OF TERMINAL IDENTIFIER
            var context = ResolveContextAtPosition(workspace, request.TextDocument.Uri, request.Position);

            var contextStackList = new List<IScopeContext>();
            while (context != null)
            {
                contextStackList.Insert(0, context);
                context = context.Parent;
            }

            var contextStack = new Stack<IScopeContext>(contextStackList);

            if (contextStack.Count > 0 && contextPath!.Count > 0)
            {
                context = null;
                foreach (var part in contextPath)
                {
                    ISymbol? symbol = null;
                    foreach (var subContext in contextStack)
                    {
                        symbol = (subContext as IDebugSymbolProvider)?.Symbols.FirstOrDefault(x => x.Name == part);
                        if (symbol != null)
                            break;
                    }

                    if (symbol is CobType symCobType)
                        context = symCobType.TagRecord;
                    else if (symbol is IScopeContext symScopeContext)
                        context = symScopeContext;
                    else if (symbol is Variable symVariable)
                        context = symVariable.Type.TagRecord;
                    else
                        break;
                }

                if (context != null)
                {
                    contextStack = new Stack<IScopeContext>();
                    contextStack.Push(context);
                }
            }

            // BUILD HOVER TOOLTIP
            var sb = new StringBuilder();

            bool isFirst = true;
            foreach (var subContext in contextStack)
            {
                if (subContext is not IDebugSymbolProvider debugSymbolProvider)
                    continue;

                foreach (var symbol in debugSymbolProvider.Symbols)
                {
                    if (symbol.Name != identifier)
                        continue;

                    if (symbol is Function function)
                        BuildFunctionHoverContents(sb, function, isFirst);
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

        private static IScopeContext? ResolveContextAtPosition(Workspace workspace, DocumentUri documentUri, Position position)
        {
            if (workspace.Artifact == null)
                return null;

            var preambleLines = 1; // TODO Really need to just get rid of the preamble...
            var path = documentUri.GetFileSystemPath();

            foreach (var x in workspace.Artifact.Functions)
            {
                if (x.Metadata == null)
                    continue;

                var startToken = x.Metadata.StartToken;
                var endToken = x.Metadata.EndToken;
                if (startToken.Filename == path
                &&  position.Line >= startToken.Line - preambleLines/* && position.Character >= startToken.Column*/
                &&  position.Line <= endToken.Line - preambleLines/* && position.Character <= endToken.Column*/)
                    return x;
            }

            foreach (var x in workspace.Artifact.Modules)
            {
                // TODO Modules can persist across multiple files...

                if (x.Metadata == null)
                    continue;

                var startToken = x.Metadata.StartToken;
                var endToken = x.Metadata.EndToken;
                if (startToken.Filename == path
                &&  position.Line >= startToken.Line - preambleLines/* && position.Character >= startToken.Column*/
                &&  position.Line <= endToken.Line - preambleLines/* && position.Character <= endToken.Column*/)
                    return x;
            }

            // TODO Resolve more contexts

            return workspace.Artifact.Modules.FirstOrDefault(x => x.IsRoot);
        }

        private static bool ResolveExpressionAtPosition(
            string contents, Position position,
            out IReadOnlyList<string>? contextPath, out string? identifier
        )
        {
            // contents = "oh.wow.neat" -> contextPath = "oh.wow", identifier = "neat"
            // contents = "neat"        -> contextPath = "", identifier = "neat"

            // TODO Improve implementation
            // TODO Respect strings and comments

            var lines = contents.Split('\n');
            var line = lines.ElementAtOrDefault(position.Line);
            if (line == null)
            {
                contextPath = null;
                identifier = null;
                return false;
            }

            int i = position.Character, j = i;
            while (i > 0)
            {
                var ch = line[i];
                if (!char.IsLetterOrDigit(ch) && ch != '_' && ch != '.')
                {
                    ++i;
                    break;
                }

                --i;
            }

            while (j < line.Length)
            {
                var ch = line[j];
                if (!char.IsLetterOrDigit(ch) && ch != '_')
                {
                    break;
                }

                ++j;
            }

            if (j <= i)
            {
                contextPath = null;
                identifier = null;
                return false;
            }

            var contextPathSubstr = line.Substring(i, j - i);
            if (contextPathSubstr.Contains('.'))
            {
                var parts = contextPathSubstr.Split('.');
                contextPath = parts.SkipLast(1).ToList();
                identifier = parts[^1];
            }
            else
            {
                identifier = contextPathSubstr;
                contextPath = Array.Empty<string>();
            }

            return true;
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