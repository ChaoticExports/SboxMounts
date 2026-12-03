using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Sandbox;

namespace SboxMounts.Unity;

/// <summary>
/// Unity Material -> s&box material on the stock complex shader. Maps the common Standard/URP/HDRP property names;
/// custom shaders (e.g. AllIn13DShader) fall back to whatever main texture and colour they expose.
/// </summary>
public static class UnityMaterials
{
	static readonly string[] ColorTextures = ["_BaseMap", "_MainTex", "_BaseColorMap", "_Albedo", "_MainTexture"];
	static readonly string[] NormalTextures = ["_BumpMap", "_NormalMap", "_Normal"];
	static readonly string[] Tints = ["_BaseColor", "_Color", "_MainColor"];

	static readonly Dictionary<(string, long), Material> Cache = new();

	public static Task<Material?> LoadAsync( UnityGameMount host, AssetPPtr ptr )
	{
		lock ( host.Gate )
		{
			var key = (ptr.FilePath ?? "", ptr.PathId);
			if ( Cache.TryGetValue( key, out var cached ) ) return Task.FromResult<Material?>( cached );

			var inst = host.Assets.Files.FirstOrDefault( f => string.Equals( f.name, ptr.FilePath, StringComparison.OrdinalIgnoreCase ) );
			if ( inst is null || ptr.PathId == 0 ) return Task.FromResult<Material?>( null );

			var mat = host.Assets.GetBaseField( inst, ptr.PathId );
			var name = mat["m_Name"].AsString;
			var props = mat["m_SavedProperties"];

			var textures = new Dictionary<string, AssetTypeValueField>( StringComparer.Ordinal );
			foreach ( var pair in props["m_TexEnvs.Array"].Children )
				textures[pair["first"].AsString] = pair["second"]["m_Texture"];

			var colors = new Dictionary<string, Color>( StringComparer.Ordinal );
			foreach ( var pair in props["m_Colors.Array"].Children )
			{
				var c = pair["second"];
				colors[pair["first"].AsString] = new Color( c["r"].AsFloat, c["g"].AsFloat, c["b"].AsFloat, c["a"].AsFloat );
			}

			var floats = new Dictionary<string, float>( StringComparer.Ordinal );
			foreach ( var pair in props["m_Floats.Array"].Children )
				floats[pair["first"].AsString] = pair["second"].AsFloat;

			var material = Material.Create( $"{host.Ident}_{name}_{ptr.PathId}", "shaders/complex.shader" );
			material.Set( "g_tColor", LoadTexture( host, inst, textures, ColorTextures ) ?? Texture.White );
			if ( LoadTexture( host, inst, textures, NormalTextures ) is { } normal )
				material.Set( "g_tNormal", normal );

			var tint = Tints.Select( t => colors.TryGetValue( t, out var c ) ? c : (Color?)null ).FirstOrDefault( c => c is not null ) ?? Color.White;
			material.Set( "g_vColorTint", tint );

			var smoothness = floats.TryGetValue( "_Smoothness", out var sm ) ? sm : floats.TryGetValue( "_Glossiness", out var gl ) ? gl : 0.3f;
			material.Set( "g_flRoughnessScaleFactor", 1f - smoothness );
			material.Set( "g_flMetalness", floats.TryGetValue( "_Metallic", out var mt ) ? mt : 0f );

			Cache[key] = material;
			return Task.FromResult<Material?>( material );
		}
	}

	static Texture? LoadTexture( UnityGameMount host, AssetsFileInstance from, Dictionary<string, AssetTypeValueField> textures, string[] names )
	{
		foreach ( var n in names )
		{
			if ( !textures.TryGetValue( n, out var ptrField ) ) continue;
			if ( ptrField["m_PathID"].AsLong == 0 ) continue;
			var ext = host.Assets.GetExtAsset( from, ptrField );
			if ( ext.baseField is null || ext.info is null || ext.info.TypeId != (int)AssetsTools.NET.Extra.AssetClassID.Texture2D ) continue;
			try
			{
				return UnityTextures.Create( host, ext.baseField, $"{host.Ident}/{n}/{ext.info.PathId}" );
			}
			catch ( Exception e )
			{
				host.Warning( $"{host.Title}: texture {n} skipped: {e.Message}" );
			}
		}
		return null;
	}
}
