using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;
using static Sandbox.ModelRenderer;
using DrawCall = Sandbox.Mounting.CompiledModel.DrawCall;
using SceneObject = SourceEngine2.Formats.WorldFile.SceneObject;

namespace SourceEngine2.Base;

sealed partial class WorldScene
{
	readonly Dictionary<Material, Material> overlays = [];

	// The same material can be a regular surface elsewhere in the map.
	Material OverlayMaterial( Material source )
	{
		if ( source.Flags.GetInt( "overlay" ) != 0 ) return source;
		if ( overlays.TryGetValue( source, out var copy ) ) return copy;
		copy = source.CreateCopy();
		copy.Attributes.Set( "overlay", 1 );
		return overlays[source] = copy;
	}

	static GameObject CreateObject( GameObject parent, string name )
	{
		var go = new GameObject( true, System.IO.Path.GetFileNameWithoutExtension( name ) ) { Parent = parent, IsStatic = true };
		go.Tags.Add( "world" );
		return go;
	}

	static ShadowRenderType Shadows( SceneObject source ) => source.BlockLight ? ShadowRenderType.ShadowsOnly :
		source.NoShadows ? ShadowRenderType.Off : ShadowRenderType.On;

	void AddObject( GameObject parent, SceneObject source, ProbeLookup probes )
	{
		var isModel = source.IsModel;
		var transform = source.Transform;
		var tint = isModel ? source.Tint : Color.White;

		// Compiler-generated world meshes can carry both lightmapped and probe-lit
		// draws. Read them once here and leave standalone props to the model loader.
		if ( parent.Scene.Lightmap?.Textures is not null && (!isModel || source.Model.Contains( "/worldnodes/", StringComparison.Ordinal ))
			&& local.Contains( source.Model + "_c" ) && local.ReadDependency( source.Model ) is { } bytes )
		{
			var file = CompiledModel.Read( bytes, local );
			var groups = isModel ? source.MeshGroups( file.DefaultMeshGroupMask ) : file.DefaultMeshGroupMask;
			var fragments = new List<Fragment>();
			foreach ( var draw in file.Draws )
			{
				if ( (draw.LodMask & 1) == 0 || (draw.MeshGroupMask & groups) == 0 || !draw.HasPositions ) continue;
				var material = isModel ? file.MaterialFor( draw.Material, source.Skin ) : draw.Material;
				fragments.Add( new Fragment( new Geometry( draw ), material, transform, tint, source.LightProbeVolume ) );
			}
			AddFragments( parent, source, fragments, probes );
			return;
		}

		if ( local.FindDependency( source.Model, ResourceType.Model ) is not { } path || Model.Load( path ) is not { IsError: false } model ) return;
		var go = CreateObject( parent, source.Model );
		go.LocalTransform = transform;
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = Shadows( source );
		if ( !isModel ) return;
		renderer.BodyGroups = source.MeshGroups( renderer.BodyGroups );
		if ( !string.IsNullOrEmpty( source.Skin ) ) renderer.MaterialGroup = source.Skin;
		renderer.Tint = tint;
	}

	void AddAggregate( GameObject parent, SceneObject source, ProbeLookup probes )
	{
		if ( local.ReadDependency( source.Model ) is not { } bytes ) return;
		var file = CompiledModel.Read( bytes, local );
		var fragments = new List<Fragment>();
		var geometry = new Dictionary<DrawCall, Geometry>();
		foreach ( var part in source.Fragments )
		{
			if ( file.AggregateDrawCall( part.DrawCall ) is not { HasPositions: true } draw ) continue;
			if ( !geometry.TryGetValue( draw, out var mesh ) ) geometry[draw] = mesh = new Geometry( draw );
			fragments.Add( new Fragment( mesh, draw.Material, part.Transform, part.Tint, part.LightProbeVolume ) );
		}
		AddFragments( parent, source, fragments, probes );
	}

	// Repeated instances share local bounds.
	sealed class Geometry
	{
		public DrawCall Draw { get; }
		public BBox Bounds { get; }

		public Geometry( DrawCall draw )
		{
			Draw = draw;
			var point = draw.GetPosition( draw.GetIndex( 0 ) );
			var bounds = new BBox( point, point );
			for ( int i = 1; i < draw.IndexCount; i++ ) bounds = bounds.AddPoint( draw.GetPosition( draw.GetIndex( i ) ) );
			Bounds = bounds;
		}
	}

	// Draws may share positions but have different lightmap or vertex colour bindings.
	readonly record struct Streams( DrawCall Draw )
	{
		public bool Equals( Streams other ) => Draw.MeshIndex == other.Draw.MeshIndex && Draw.VertexBuffers.SequenceEqual( other.Draw.VertexBuffers );

		public override int GetHashCode()
		{
			var hash = new HashCode();
			hash.Add( Draw.MeshIndex );
			foreach ( var binding in Draw.VertexBuffers ) hash.Add( binding );
			return hash.ToHashCode();
		}
	}

	readonly record struct Fragment( Geometry Geometry, string Material, Transform Transform, Color InstanceTint, int Handshake )
	{
		public DrawCall Draw => Geometry.Draw;
		public BBox Bounds => Geometry.Bounds;
		public Color Tint => InstanceTint * Draw.Tint;

		public int Probe( ProbeLookup probes )
		{
			if ( Draw.Lightmapped || Draw.VertexLit ) return 0;
			return Handshake != 0 ? Handshake : probes.Find( Bounds.Transform( Transform ) );
		}
	}

	void AddFragments( GameObject parent, SceneObject source, IEnumerable<Fragment> fragments, ProbeLookup probes )
	{
		var name = source.Model;
		foreach ( var group in fragments.GroupBy( f => (f.Material, new Streams( f.Draw ), f.Tint, Probe: f.Probe( probes ), Baked: f.Draw.Lightmapped) ) )
		{
			if ( local.FindMaterial( name, group.Key.Material ) is not { } path ) continue;
			if ( Material.Load( path ) is not { IsError: false } material ) continue;
			if ( material.Attributes.GetInt( "SkyOccluder" ) != 0 ) continue;
			// Aggregates submit in the opaque pass. Blended surfaces must draw after it.
			bool overlay = source.Overlay;
			if ( overlay ) material = OverlayMaterial( material );
			bool water = waterVolumes.Count != 0 && material.Attributes.GetInt( "WaterSurface" ) != 0;
			bool sorted = water || overlay || material.Flags.IsTranslucent || material.Flags.GetInt( "bWantsFBCopyTexture" ) != 0;
			foreach ( var batch in group.Chunk( sorted ? 1 : AggregateRenderer.MaxFragments ) )
			{
				if ( water && CreateWater( parent, batch[0].Bounds.Transform( batch[0].Transform ) ) ) continue;

				var infos = sorted ? null : new List<AggregateFragmentInfo>( batch.Length );
				if ( infos is not null )
					foreach ( var fragment in batch )
						infos.Add( new AggregateFragmentInfo( fragment.Bounds ) { LocalTransform = fragment.Transform } );

				var mesh = CreateMesh( material, batch );
				var boundsOfMesh = sorted ? batch[0].Bounds : batch[0].Draw.MeshBounds;
				mesh.Bounds = boundsOfMesh;
				var model = Model.Builder.WithName( $"{ResourcePrefix}/aggregate_{models.Count}.vmdl" ).WithViewBounds( boundsOfMesh ).AddMesh( mesh ).Create();
				models.Add( model );
				var go = CreateObject( parent, name );
				if ( sorted )
				{
					go.LocalTransform = batch[0].Transform;
					var surface = go.AddComponent<CompiledMeshRenderer>( false );
					surface.Model = model;
					surface.Tint = group.Key.Tint;
					surface.RenderType = Shadows( source );
					surface.Lightmapped = group.Key.Baked;
					surface.OverlayOrder = overlay ? source.OverlayRenderOrder : null;
					surface.Enabled = true;
					continue;
				}

				var renderer = go.AddComponent<AggregateRenderer>( false );
				renderer.Model = model;
				renderer.Fragments = infos;
				renderer.Tint = group.Key.Tint;
				renderer.RenderType = Shadows( source );
				renderer.LightProbeHandshake = group.Key.Probe;
				renderer.Lightmapped = group.Key.Baked && parent.Scene.Lightmap?.Textures is not null;
				renderer.Enabled = true;
			}
		}
	}

	static Mesh CreateMesh( Material material, Fragment[] batch )
	{
		var indices = new int[batch.Sum( f => f.Draw.IndexCount )];
		int offset = 0;
		foreach ( var fragment in batch )
		{
			for ( int i = 0; i < fragment.Draw.IndexCount; i++ )
				indices[offset++] = fragment.Draw.GetIndex( i );
		}

		var mesh = batch[0].Draw.CreateMesh( material, indices );
		offset = batch[0].Draw.IndexCount;
		mesh.SetIndexRange( 0, offset );
		for ( int i = 1; i < batch.Length; i++ )
		{
			mesh.AddSubMesh( material, offset, batch[i].Draw.IndexCount );
			offset += batch[i].Draw.IndexCount;
		}
		return mesh;
	}
}
