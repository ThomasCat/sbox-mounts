using IWEngine.Formats;

namespace IWEngine.IW4;

/// <summary>The streaks of light that bullets draw on their way.</summary>
public sealed class Mw2Tracers : Component
{
	sealed record Streak( TracerData Data, Vector3 From, Vector3 Way, float Distance, float Start );

	readonly List<Streak> _streaks = [];
	readonly Vertex[] _vertices = new Vertex[24];
	SceneCustomObject _drawer;
	Material _material;
	RenderAttributes _attributes;
	float _now;

	internal static void Add( Scene scene, TracerData data, Vector3 from, Vector3 to )
	{
		if ( data is null || scene is null || Application.IsDedicatedServer || from.Distance( to ) < 1 ) return;
		var tracers = scene.GetAllComponents<Mw2Tracers>().FirstOrDefault();
		if ( !tracers.IsValid() )
		{
			var go = scene.CreateObject( true );
			go.Name = "MW2 tracers";
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			tracers = go.AddComponent<Mw2Tracers>();
		}
		tracers._streaks.Add( new Streak( data, from, (to - from).Normal, from.Distance( to ), Time.Now ) );
	}

	protected override void OnEnabled()
	{
		_material = Material.FromShader( "shaders/iw/fx.shader" );
		_drawer = new SceneCustomObject( Scene.SceneWorld ) { RenderOverride = Draw };
	}

	protected override void OnDisabled()
	{
		_drawer?.Delete();
		_drawer = null;
		_streaks.Clear();
	}

	protected override void OnUpdate()
	{
		_now = Time.Now;
		_streaks.RemoveAll( s => (_now - s.Start) * s.Data.Speed - s.Data.Length > s.Distance );
	}

	void Draw( SceneObject _ )
	{
		if ( Mw2Mount.Current is not { } mount || _material is null ) return;
		var camera = Graphics.CameraPosition;
		foreach ( var streak in _streaks )
		{
			var data = streak.Data;
			var look = mount.EffectMaterial( data.Material ?? "gfx_tracer" );
			if ( look.Texture is null ) continue;
			float gone = (_now - streak.Start) * data.Speed;
			float head = Math.Clamp( gone, 0, streak.Distance ), tail = Math.Clamp( gone - data.Length, 0, streak.Distance );
			if ( head - tail < 1 ) continue;
			var side = Vector3.Cross( streak.Way, camera - (streak.From + streak.Way * (head + tail) / 2) );
			if ( side.LengthSquared < 0.0001f ) continue;
			side = side.Normal * data.Width / 2;

			// four lengths between its five colours
			Vertex At( int part, int edge )
			{
				var place = streak.From + streak.Way * MathX.Lerp( tail, head, part / 4f ) + side * edge;
				var c = data.Colors[part];
				return new Vertex( place, new Vector4( part / 4f, edge < 0 ? 0 : 1, 0, -1 ), new Color( c[0], c[1], c[2], c[3] ).ToColor32() );
			}
			int v = 0;
			for ( int i = 0; i < 4; i++ )
			{
				var (a, b, c, d) = (At( i, -1 ), At( i + 1, -1 ), At( i + 1, 1 ), At( i, 1 ));
				_vertices[v++] = a; _vertices[v++] = b; _vertices[v++] = c;
				_vertices[v++] = a; _vertices[v++] = c; _vertices[v++] = d;
			}
			_attributes ??= new RenderAttributes();
			_attributes.Set( "EffectTexture", look.Texture );
			_attributes.Set( "FxFrameValid", false );
			_attributes.SetCombo( "D_FX_BLEND", look.Blend );
			Graphics.Draw( _vertices.AsSpan( 0, v ), v, _material, _attributes );
		}
	}
}
