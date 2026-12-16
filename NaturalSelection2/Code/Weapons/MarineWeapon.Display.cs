using System;

namespace NS2;

public sealed partial class MarineWeapon
{
	Material lights;
	Texture screen;
	Bitmap panel;
	int lastValue, lastReserve;

	void BindDisplay()
	{
		for ( int i = 0; i < view.Materials.Count; i++ )
		{
			var source = view.Materials.GetOriginal( i );
			if ( source.Name.EndsWith( "/shotgun_view_lights.material.vmat" ) )
			{
				lights = source.CreateCopy();
				view.Materials.SetOverride( i, lights );
				continue;
			}
			if ( !source.Name.EndsWith( "_display.material.vmat" ) && !source.Name.EndsWith( "_screen.material.vmat" ) ) continue;

			var (width, height) = Kind switch
			{
				WeaponKind.Rifle or WeaponKind.Mine => (256, 417),
				WeaponKind.Flamethrower => (128, 256),
				WeaponKind.Hmg => (256, 160),
				WeaponKind.Shotgun => (256, 128),
				_ => (256, 256)
			};
			panel = new Bitmap( width, height );
			screen = Texture.Create( width, height ).WithDynamicUsage().Finish();
			var material = source.CreateCopy();
			material.Set( "g_tEmissiveMap", screen );
			view.Materials.SetOverride( i, material );
			lastValue = int.MinValue;
		}
	}

	protected override void DestroyViewModel()
	{
		base.DestroyViewModel();
		panel?.Dispose();
		panel = null;
		screen?.Dispose();
		screen = null;
		lights = null;
		view = null;
		playback = null;
	}

	void UpdateDisplay()
	{
		if ( panel is null ) return;
		var value = UsesClips ? Clip1 : Ammo1;
		var reserve = UsesClips ? Ammo1 : 0;
		int max = UsesClips ? ClipMaxSize : StartingAmmo;
		if ( Kind == WeaponKind.Welder )
		{
			value = weldTarget is { MaxArmour: > 0 } target
				? (int)(100 * target.Armour / target.MaxArmour) : -1;
			max = 100;
		}
		if ( value == lastValue && reserve == lastReserve ) return;
		lastValue = value;
		lastReserve = reserve;
		lights?.Set( "g_flAmmo", (float)value );

		var width = panel.Width;
		var height = panel.Height;
		var color = value >= 0 && value * 4 <= max ? new Color( 1, 0.25f, 0.1f ) : new Color( 0.45f, 0.95f, 1 );
		panel.Clear( new Color( 0.01f, 0.1f, 0.16f ) );
		// The launcher shares one texture between the sight and the counter.
		int left = 0;
		if ( Kind == WeaponKind.GrenadeLauncher )
		{
			width /= 2;
			left = width;
			panel.SetFill( color );
			for ( int i = 1; i <= max; i++ )
			{
				float half = width * (0.1f + i * 0.04f);
				panel.DrawRect( new Rect( width / 2 - half, height * i / (max + 1), half * 2, 4 ) );
			}
		}
		var text = Kind == WeaponKind.Welder ? value < 0 ? "--" : $"{value}%" : value.ToString();
		var size = Math.Min( width * (1.55f / text.Length), height * 0.59f );
		Draw( text, size, height * 0.37f );
		panel.SetFill( color );
		var bars = Math.Clamp( max, 1, 16 );
		float step = width * 0.9f / bars;
		for ( int i = 0; i < bars && i * max < value * bars; i++ )
			panel.DrawRect( new Rect( left + width * 0.05f + i * step, height * 0.74f, step * 0.83f, height * 0.08f ) );
		if ( UsesClips ) Draw( reserve.ToString(), height * 0.14f, height * 0.91f );
		screen.Update( panel );

		void Draw( string label, float fontSize, float y )
		{
			var scope = new TextRendering.Scope( label, color, fontSize, weight: 800 );
			var dimensions = scope.Measure();
			panel.DrawText( scope, new Rect( left + (width - dimensions.x) / 2, y - dimensions.y / 2, 0, 0 ), TextFlag.LeftTop );
		}
	}
}
