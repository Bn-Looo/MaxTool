using System.Collections.Generic;
using System.Text;

namespace MaxTool.Core.Discovery;

public static class VdfParser
{
	private enum TokenKind
	{
		String,
		OpenBrace,
		CloseBrace
	}

	private readonly record struct Token(TokenKind Kind, string Text);

	public static VdfNode Parse(string content)
	{
		List<Token> tokens = Lex(content);
		int cursor = 0;
		VdfNode vdfNode = new VdfNode();
		ReadObject(tokens, ref cursor, vdfNode);
		return vdfNode;
	}

	private static void ReadObject(List<Token> tokens, ref int cursor, VdfNode owner)
	{
		while (cursor < tokens.Count)
		{
			Token token = tokens[cursor];
			if (token.Kind == TokenKind.CloseBrace)
			{
				cursor++;
				break;
			}
			if (token.Kind != 0)
			{
				cursor++;
				continue;
			}
			cursor++;
			if (cursor >= tokens.Count)
			{
				break;
			}
			Token token2 = tokens[cursor];
			if (token2.Kind == TokenKind.OpenBrace)
			{
				cursor++;
				if (!owner.Children.TryGetValue(token.Text, out VdfNode? value))
				{
					value = new VdfNode();
					owner.Children[token.Text] = value;
				}
				ReadObject(tokens, ref cursor, value);
			}
			else if (token2.Kind == TokenKind.String)
			{
				owner.Children[token.Text] = new VdfNode
				{
					Value = token2.Text
				};
				cursor++;
			}
		}
	}

	private static List<Token> Lex(string content)
	{
		List<Token> list = new List<Token>();
		int position = 0;
		while (position < content.Length)
		{
			char c = content[position];
			if (char.IsWhiteSpace(c))
			{
				position++;
				continue;
			}
			if (c == '/' && position + 1 < content.Length && content[position + 1] == '/')
			{
				position += 2;
				while (true)
				{
					bool flag = position < content.Length;
					if (flag)
					{
						char c2 = content[position];
						flag = (c2 != '\n' && c2 != '\r') || 1 == 0;
					}
					if (!flag)
					{
						break;
					}
					position++;
				}
				continue;
			}
			if (c == '{' || c == '}')
			{
				list.Add(new Token((c == '{') ? TokenKind.OpenBrace : TokenKind.CloseBrace, c.ToString()));
				position++;
				continue;
			}
			if (c == '"')
			{
				position++;
				list.Add(new Token(TokenKind.String, ReadQuoted(content, ref position)));
				continue;
			}
			int num = position;
			while (true)
			{
				bool flag2 = position < content.Length && !char.IsWhiteSpace(content[position]);
				if (flag2)
				{
					char c3 = content[position];
					flag2 = (c3 != '"' && c3 != '{' && c3 != '}') || 1 == 0;
				}
				if (!flag2)
				{
					break;
				}
				position++;
			}
			int num2 = num;
			list.Add(new Token(TokenKind.String, content.Substring(num2, position - num2)));
		}
		return list;
	}

	private static string ReadQuoted(string content, ref int position)
	{
		StringBuilder stringBuilder = new StringBuilder();
		while (position < content.Length)
		{
			char c = content[position];
			if (c == '\\' && position + 1 < content.Length)
			{
				char c2 = content[position + 1];
				StringBuilder stringBuilder2 = stringBuilder;
				stringBuilder2.Append(c2 switch
				{
					'n' => '\n', 
					'r' => '\r', 
					't' => '\t', 
					'\\' => '\\', 
					'"' => '"', 
					_ => c2, 
				});
				position += 2;
			}
			else
			{
				if (c == '"')
				{
					position++;
					break;
				}
				stringBuilder.Append(c);
				position++;
			}
		}
		return stringBuilder.ToString();
	}
}
