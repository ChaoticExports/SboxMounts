using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Sandbox;

namespace SboxMounts.Unity;

/// <summary>
/// Unity Material -> s&box material on the stock complex shader. Maps the common Standard/URP/HDRP property names;
/// custom shaders (e.g. AllIn13DShader) fall back to whatever main texture and colour they expose.
/// Not yet mapped: texture tiling/offset (m_Scale/m_Offset), alpha clip / transparency, smoothness from alpha.
/// </summary>
public static class UnityMaterials
{
	// Standard/URP/HDRP names first, then Synty POLYGON ("Synty/Generic_*": _Albedo_Map) and Sidekick
	// ("Sidekick_ShaderGraph": _ColorMap, a small palette texture the UVs index into).
	static readonly string[] ColorTextures = ["_BaseMap", "_MainTex", "_BaseColorMap", "_Albedo", "_MainTexture", "_Albedo_Map", "_ColorMap", "_Base_Texture", "_Texture_Map"];
	static readonly string[] NormalTextures = ["_BumpMap", "_NormalMap", "_Normal", "_Normal_Map"];
	static readonly string[] Tints = ["_BaseColor", "_Color", "_MainColor"];

	static Texture? _flatNormal;

	/// <summary>1x1 tangent-space "straight up" normal (128, 128, 255). Main thread.</summary>
	static Texture FlatNormal => _flatNormal.IsValid() ? _flatNormal! : (_flatNormal = Texture.Create( 1, 1, ImageFormat.RGBA8888 )
		.WithData( new byte[] { 128, 128, 255, 255 } )
		.Finish());

	sealed record Props( string Name, Texture? Color, Texture? Normal, Color Tint, float Roughness, float Metalness );

	/// <summary>
	/// Step 1 (any thread, under Gate): read properties and decode textures. Step 2 (main thread): create the material,
	/// since Material.Create asserts it's on the main thread.
	/// </summary>
	public static async Task<Material?> LoadAsync( UnityGameMount host, AssetPPtr ptr )
	{
		var key = ((ptr.FilePath ?? "").ToLowerInvariant(), ptr.PathId);

		// Already on the main thread and built: skip re-reading the properties.
		if ( ThreadSafe.IsMainThread && host.MaterialCache.TryGetValue( key, out var early ) ) return early;

		Props? props;
		lock ( host.Gate )
		{
			props = ReadProps( host, ptr );
		}
		if ( props is null ) return null;

		if ( !ThreadSafe.IsMainThread )
			await GameTask.MainThread();

		// Main thread only from here: check again, another load may have created it meanwhile.
		if ( host.MaterialCache.TryGetValue( key, out var cached ) ) return cached;

		var material = Material.Create( $"{host.Ident}_{props.Name}_{ptr.PathId}", "shaders/complex.shader" );
		material.Set( "g_tColor", props.Color ?? Texture.White );
		// A runtime complex.shader material leaves every other texture slot on the engine's 2x2 checker, which showed
		// as a black/white checker in ambient light (AO slot). Bind neutral textures to every slot we don't map.
		material.Set( "g_tNormal", props.Normal ?? FlatNormal );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		material.Set( "g_tMetalness", Texture.White ); // scaled by g_flMetalness
		material.Set( "g_tTintMask", Texture.White );
		material.Set( "g_tSelfIllumMask", Texture.Black );
		material.Set( "g_vColorTint", props.Tint );
		material.Set( "g_flRoughnessScaleFactor", props.Roughness );
		material.Set( "g_flMetalness", props.Metalness );

		host.MaterialCache[key] = material;
		return material;
	}

	static Props? ReadProps( UnityGameMount host, AssetPPtr ptr )
	{
		var inst = host.Assets.Files.FirstOrDefault( f => string.Equals( f.name, ptr.FilePath, StringComparison.OrdinalIgnoreCase ) );
		if ( inst is null || ptr.PathId == 0 ) return null;

		var mat = host.Assets.GetBaseField( inst, ptr.PathId );
		var saved = mat["m_SavedProperties"];

		var textures = new Dictionary<string, AssetPPtr>( StringComparer.Ordinal );
		foreach ( var pair in saved["m_TexEnvs.Array"].Children )
			textures[pair["first"].AsString] = AssetPPtr.FromField( pair["second"]["m_Texture"] );

		var colors = new Dictionary<string, Color>( StringComparer.Ordinal );
		foreach ( var pair in saved["m_Colors.Array"].Children )
		{
			var c = pair["second"];
			colors[pair["first"].AsString] = new Color( c["r"].AsFloat, c["g"].AsFloat, c["b"].AsFloat, c["a"].AsFloat );
		}

		var floats = new Dictionary<string, float>( StringComparer.Ordinal );
		foreach ( var pair in saved["m_Floats.Array"].Children )
			floats[pair["first"].AsString] = pair["second"].AsFloat;

		var tint = Tints.Select( t => colors.TryGetValue( t, out var c ) ? c : (Color?)null ).FirstOrDefault( c => c is not null ) ?? Color.White;
		var smoothness = floats.TryGetValue( "_Smoothness", out var sm ) ? sm : floats.TryGetValue( "_Glossiness", out var gl ) ? gl : 0.3f;
		var metal = floats.TryGetValue( "_Metallic", out var mt ) ? mt : 0f;

		return new Props(
			mat["m_Name"].AsString,
			FindTexture( host, inst, textures, ColorTextures, false ),
			FindTexture( host, inst, textures, NormalTextures, true ),
			tint,
			Math.Clamp( 1f - smoothness, 0f, 1f ),
			Math.Clamp( metal, 0f, 1f ) );
	}

	static Texture? FindTexture( UnityGameMount host, AssetsFileInstance from, Dictionary<string, AssetPPtr> textures, string[] names, bool normalMap )
	{
		foreach ( var n in names )
		{
			if ( !textures.TryGetValue( n, out var p ) || p.PathId == 0 ) continue;
			var file = host.Resolve( from, p.FileId );
			if ( file is null ) continue;
			var info = file.file.GetAssetInfo( p.PathId );
			if ( info is null || info.TypeId != (int)AssetClassID.Texture2D ) continue;
			if ( host.GetTexture( file, p.PathId, normalMap ) is { } texture ) return texture;
		}
		return null;
	}
}
