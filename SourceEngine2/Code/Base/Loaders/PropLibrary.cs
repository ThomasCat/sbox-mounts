using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SourceEngine2.Base;

// Shared by models and embedded map models. Compiled prop data has its
// inheritance flattened, older games ship the original KeyValues script.
sealed class PropLibrary
{
	public readonly record struct Settings( float Health, float Damage, float Radius )
	{
		public static Settings Empty => new( -1, -1, -1 );
	}

	readonly Dictionary<string, Settings> entries = new( StringComparer.OrdinalIgnoreCase );

	public PropLibrary( Content content )
	{
		if ( content.Read( "scripts/propdata.vdata_c" ) is { } compiled )
		{
			foreach ( var (name, value) in CompiledResource.Read( compiled ).ReadData() )
			{
				if ( value is not Dictionary<string, object> fields ) continue;
				float Number( string key ) => Convert.ToSingle( fields.GetValueOrDefault( key, -1 ), CultureInfo.InvariantCulture );
				entries[name] = new( Number( "health" ), Number( "explosive_damage" ), Number( "explosive_radius" ) );
			}
		}
		else if ( content.Read( "scripts/propdata.txt" ) is { } script )
		{
			ReadScript( Encoding.UTF8.GetString( script ) );
		}
	}

	public Settings Find( string name ) => entries.GetValueOrDefault( name, Settings.Empty );

	void ReadScript( string text )
	{
		// Old scripts define each base before its derived entries. A zero
		// health inherited from a base is an explicit indestructible prop.
		string name = null;
		foreach ( var line in text.AsSpan().EnumerateLines() )
		{
			var field = line.Trim();
			if ( field.IsEmpty || field[0] != '"' ) continue;
			var end = field[1..].IndexOf( '"' ) + 1;
			if ( end == 0 ) continue;
			var key = field[1..end];
			var rest = field[(end + 1)..].TrimStart();
			if ( rest.IsEmpty || rest.StartsWith( "//" ) )
			{
				name = key.ToString();
				continue;
			}

			if ( name is null || rest[0] != '"' ) continue;
			var close = rest[1..].IndexOf( '"' ) + 1;
			if ( close == 0 ) continue;
			var value = rest[1..close];
			if ( key is "base" ) entries.TryAdd( name, Find( value.ToString() ) );
			if ( key is "health" && float.TryParse( value, CultureInfo.InvariantCulture, out var health ) )
				entries[name] = Find( name ) with { Health = health };
		}
	}
}
