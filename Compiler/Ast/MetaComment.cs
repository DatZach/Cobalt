namespace Compiler.Ast
{
    internal sealed class MetaComment
    {
        /*
         * Description
         * @param
         * @return
         * @deprecated
         * @ignore
         */

        public string? Description { get; init; }

        public IReadOnlyDictionary<string, string>? Parameters { get; init; }

        public string? Return { get; init; }

        public bool IsDeprecated { get; init; }

        public bool Ignore { get; init; }

        private MetaComment()
        {
            // NOTE Private ctor to enforce factory pattern
        }

        public static MetaComment? FromWhitespaceValue(string value)
        {
            string? description = null;
            Dictionary<string, string>? parameters = null;
            string? @return = null;
            bool isDeprecated = false;
            bool ignore = false;

            int state = 0;
            for (int i = 0; i < value.Length; ++i)
            {
                var ch0 = value.ElementAtOrDefault(i + 0);
                var ch1 = value.ElementAtOrDefault(i + 1);

                if ((ch0 == '*' && ch1 == '/') || ch1 == '\0')
                    break;
                else if (ch0 == '\n')
                {
                    for (; i < value.Length; ++i)
                    {
                        if (!char.IsWhiteSpace(value[i]) && value[i] != '*')
                            break;
                    }

                    --i;
                    continue;
                }

                switch (state)
                {
                    case 0: // Parse Preamble
                        if (ch0 == '/' && ch1 == '*')
                        {
                            for (i += 2; i < value.Length; ++i)
                            {
                                if (!char.IsWhiteSpace(value[i]) && value[i] != '*')
                                    break;
                            }

                            --i;
                            state = 1;
                        }
                        break;

                    case 1: // Parse Directive
                    {
                        if (char.IsWhiteSpace(ch0))
                            break;

                        if (ch0 == '@')
                        {
                            var j = ++i;
                            for (; j < value.Length && char.IsLetter(value[j]); ++j) ;

                            var directive = j >= i ? value.Substring(i, j - i) : "";
                            i = j;

                            if (directive == "param")
                                state = 3;
                            else if (directive == "return")
                                state = 4;
                            else if (directive == "deprecated")
                                isDeprecated = true;
                            else if (directive == "ignore")
                                ignore = true;
                            else
                                return null;
                        }
                        else
                        {
                            state = 2;
                            --i;
                        }

                        break;
                    }

                    case 2: // Parse Description
                    {
                        description ??= "";

                        int j = i;
                        for (; j < value.Length; ++j)
                        {
                            ch0 = value[j];
                            if (ch0 == '@')
                            {
                                state = 1;
                                --j;
                                break;
                            }
                            else if (ch0 == '\n')
                            {
                                --j;
                                break;
                            }
                        }

                        description += j >= i ? value.Substring(i, j - i) : "";
                        i = j;
                        break;
                    }

                    case 3: // Parse Param
                    {
                        parameters ??= new Dictionary<string, string>();

                        int j = i;
                        for (; j < value.Length; ++j)
                        {
                            ch0 = value[j];
                            if (ch0 == '@' || ch0 == '\n')
                            {
                                state = 1;
                                --j;
                                break;
                            }
                            else if (char.IsWhiteSpace(ch0))
                                break;
                        }

                        var paramName = j >= i ? value.Substring(i, j - i) : "";
                        i = j + 1;

                        j = i;
                        for (; j < value.Length; ++j)
                        {
                            ch0 = value[j];
                            if (ch0 == '@' || ch0 == '\n')
                            {
                                state = 1;
                                --j;
                                break;
                            }
                        }

                        var paramValue = j >= i ? value.Substring(i, j - i) : "";
                        i = j;

                        parameters[paramName] = paramValue;
                        break;
                    }

                    case 4: // Parse Return
                    {
                        @return ??= "";

                        int j = i;
                        for (; j < value.Length; ++j)
                        {
                            ch0 = value[j];
                            if (ch0 == '@' || ch0 == '\n')
                            {
                                state = 1;
                                --j;
                                break;
                            }
                        }

                        @return += j >= i ? value.Substring(i, j - i) : "";
                        i = j;

                        break;
                    }
                }
            }

            return new MetaComment
            {
                Description = description,
                Parameters = parameters,
                Return = @return,
                IsDeprecated = isDeprecated,
                Ignore = ignore
            };
        }
    }
}
