using System;

namespace Source1;

internal static class ScriptTokens
{
	internal readonly record struct Token( string Text, int Line );

	/// <summary>The remaining tokens on a line, as the engine reads optional parameters.</summary>
	internal static List<string> Rest( List<Token> tokens, ref int i, int line )
	{
		var result = new List<string>();
		while ( i < tokens.Count && tokens[i].Line == line && tokens[i].Text is not "{" and not "}" )
			result.Add( tokens[i++].Text );
		return result;
	}

	/// <summary>The lines of a braced block, starting at its opening brace.</summary>
	internal static List<List<string>> Block( List<Token> tokens, ref int i )
	{
		var lines = new List<List<string>>();
		if ( i >= tokens.Count || tokens[i].Text != "{" )
			return lines;

		i++;
		while ( i < tokens.Count && tokens[i].Text != "}" )
		{
			var line = Rest( tokens, ref i, tokens[i].Line );
			if ( line.Count > 0 )
				lines.Add( line );
			else
				i++;
		}
		i++;
		return lines;
	}

	internal static List<Token> Tokenize( string text )
	{
		var tokens = new List<Token>();
		var line = 0;
		var i = 0;
		while ( i < text.Length )
		{
			var c = text[i];
			if ( c == '\n' )
			{
				line++;
				i++;
			}
			else if ( char.IsWhiteSpace( c ) )
			{
				i++;
			}
			else if ( c == '/' && i + 1 < text.Length && text[i + 1] == '/' )
			{
				while ( i < text.Length && text[i] != '\n' )
					i++;
			}
			else if ( c is '{' or '}' )
			{
				tokens.Add( new Token( c.ToString(), line ) );
				i++;
			}
			else if ( c == '"' )
			{
				var end = text.IndexOf( '"', i + 1 );
				if ( end < 0 )
					end = text.Length;
				tokens.Add( new Token( text[(i + 1)..end], line ) );
				i = end + 1;
			}
			else
			{
				var start = i;
				while ( i < text.Length && !char.IsWhiteSpace( text[i] ) && text[i] is not '{' and not '}' )
					i++;
				tokens.Add( new Token( text[start..i], line ) );
			}
		}
		return tokens;
	}
}
