using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace SourceEngine2.Base;

sealed class SoundscapeLoader( List<SoundscapeLoader.Loop> loops ) : ResourceLoader
{
	internal readonly record struct Loop( string Path, float Volume );

	protected override object Load()
	{
		var soundscape = new Soundscape();
		if ( Application.IsHeadless ) return soundscape;

		foreach ( var loop in loops )
		{
			if ( SoundFile.Load( loop.Path ) is not { IsValid: true } sound ) continue;
			soundscape.LoopedSounds.Add( new() { SoundFile = sound, Volume = loop.Volume } );
		}
		return soundscape;
	}
}
