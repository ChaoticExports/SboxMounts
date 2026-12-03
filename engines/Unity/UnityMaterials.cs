using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Sandbox;

namespace SboxMounts.Unity;

/// <summary>
/// Unity Material -> s&box material on the stock complex shader. Maps the common Standard/URP/HDRP property names;
/// custom shaders (e.g. AllIn13DShader) fall back to whatever main texture and colour they expose.
/// Transparent materials (URP _Surface 1, or a render queue of 3000+) turn on F_TRANSLUCENT with the colour's alpha as
/// opacity; _AlphaClip turns on F_ALPHA_TEST at _Cutoff. The main texture's tiling/offset maps to g_vTexCoordScale/Offset.
/// Not yet mapped: smoothness from alpha, emission.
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

	sealed record Props( string Name, Texture? Color, Texture? Normal, Color Tint, float Roughness, float Metalness,
		bool Translucent, bool AlphaTest, float Cutoff, Vector2 TexScale, Vector2 TexOffset );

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
		// The tint's alpha is opacity, which goes through g_flOpacityScale below, not the tint.
		material.Set( "g_vColorTint", props.Tint.WithAlpha( 1f ) );
		// complex.shader has one UV transform for every slot; Unity's main texture tiling is the one that matters.
		material.Set( "g_vTexCoordScale", props.TexScale );
		material.Set( "g_vTexCoordOffset", props.TexOffset );
		if ( props.Translucent )
		{
			// complex.shader's opacity is the colour texture's alpha times g_flOpacityScale; Unity's is the tint's alpha
			// times the texture's, so the tint alpha goes in the scale. Glass shouldn't block the sun either.
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.SetFeature( "F_DO_NOT_CAST_SHADOWS", 1 );
			material.Set( "g_flOpacityScale", props.Tint.a );
		}
		else if ( props.AlphaTest ) // translucent wins: blending already fades the clipped texels
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			material.Set( "g_flAlphaTestReference", props.Cutoff );
		}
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
		var tiling = new Dictionary<string, (Vector2 Scale, Vector2 Offset)>( StringComparer.Ordinal );
		foreach ( var pair in saved["m_TexEnvs.Array"].Children )
		{
			var env = pair["second"];
			textures[pair["first"].AsString] = AssetPPtr.FromField( env["m_Texture"] );
			var scale = env["m_Scale"].IsDummy ? Vector2.One : new Vector2( env["m_Scale"]["x"].AsFloat, env["m_Scale"]["y"].AsFloat );
			var offset = env["m_Offset"].IsDummy ? Vector2.Zero : new Vector2( env["m_Offset"]["x"].AsFloat, env["m_Offset"]["y"].AsFloat );
			if ( scale.x == 0 || scale.y == 0 ) scale = Vector2.One; // a zero scale would collapse the texture to one texel
			tiling[pair["first"].AsString] = (scale, offset);
		}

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

		// URP/Synty transparent surface, or a custom queue in Unity's Transparent range (3000-4999). Additive particle
		// materials in that range come out alpha-blended rather than additive; fine for level glass.
		var queue = mat["m_CustomRenderQueue"].IsDummy ? -1 : mat["m_CustomRenderQueue"].AsInt;
		var translucent = (floats.TryGetValue( "_Surface", out var surface ) && surface >= 0.5f) || queue is >= 3000 and < 5000;
		var alphaTest = floats.TryGetValue( "_AlphaClip", out var clip ) && clip >= 0.5f;
		var cutoff = floats.TryGetValue( "_Cutoff", out var co ) ? co : 0.5f;

		var color = FindTexture( host, inst, textures, ColorTextures, false, out var colorName );
		var (texScale, texOffset) = colorName is not null && tiling.TryGetValue( colorName, out var t ) ? t : (Vector2.One, Vector2.Zero);

		return new Props(
			mat["m_Name"].AsString,
			color,
			FindTexture( host, inst, textures, NormalTextures, true, out _ ),
			tint,
			Math.Clamp( 1f - smoothness, 0f, 1f ),
			Math.Clamp( metal, 0f, 1f ),
			translucent,
			alphaTest,
			Math.Clamp( cutoff, 0f, 1f ),
			texScale,
			texOffset );
	}

	static Texture? FindTexture( UnityGameMount host, AssetsFileInstance from, Dictionary<string, AssetPPtr> textures, string[] names, bool normalMap, out string? found )
	{
		found = null;
		foreach ( var n in names )
		{
			if ( !textures.TryGetValue( n, out var p ) || p.PathId == 0 ) continue;
			var file = host.Resolve( from, p.FileId );
			if ( file is null ) continue;
			var info = file.file.GetAssetInfo( p.PathId );
			if ( info is null || info.TypeId != (int)AssetClassID.Texture2D ) continue;
			if ( host.GetTexture( file, p.PathId, normalMap ) is { } texture ) { found = n; return texture; }
		}
		return null;
	}
}
