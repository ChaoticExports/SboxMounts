// Unity lit surface for the s&box Unity mount: the common ground of URP/Lit and Synty's Generic_* graphs, written
// from scratch to match what those shaders compute (see engines/Unity/UnityMaterials.cs for the property mapping).
//
//   albedo   = colour map * tint, then lerped to (colour map * skin colour) by the skin mask and to
//              (colour map * hair colour) by the hair mask (Synty Generic_Standard)
//   normal   = Unity normal map, decoded the way Unity's UnpackNormalmapRGorAG does (x = r * a, y = g), so DXT5nm
//              (BC3, x in alpha) and plain RGB/BC5/BC7 normal maps all work without a CPU repack; scaled by strength
//   metal/smooth = constants, or the metallic map's R and A when g_flUseMetalSmoothMap is 1
//   emission = emission map * emission colour (HDR, already linear)
//   alpha    = colour map alpha * tint alpha (cutout via F_ALPHA_TEST, blended via F_TRANSLUCENT)
//
// Colours arrive from C# already in linear space.

HEADER
{
	Description = "Unity mount: lit (URP Lit / Synty Generic)";
	Version = 1;
}

FEATURES
{
	#include "common/features.hlsl"
	Feature( F_ALPHA_TEST, 0..1, "Rendering" );
	Feature( F_TRANSLUCENT, 0..1, "Rendering" );
	FeatureRule( Allow1( F_ALPHA_TEST, F_TRANSLUCENT ), "Translucent and Alpha Test are not compatible" );
}

MODES
{
	Forward();
	Depth( S_MODE_DEPTH );
	ToolsShadingComplexity( "tools_shading_complexity.shader" );
}

COMMON
{
	#include "common/shared.hlsl"
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput i )
	{
		PixelInput o = ProcessVertex( i );
		return FinalizeVertex( o );
	}
}

PS
{
	StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
	StaticCombo( S_TRANSLUCENT, F_TRANSLUCENT, Sys( ALL ) );
	StaticCombo( S_ADDITIVE_BLEND, F_ADDITIVE_BLEND, Sys( ALL ) );
	StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );

	#include "common/pixel.hlsl"

	BoolAttribute( DoNotCastShadows, F_DO_NOT_CAST_SHADOWS ? true : false );
	BoolAttribute( renderbackfaces, F_RENDER_BACKFACES ? true : false );
	RenderState( CullMode, F_RENDER_BACKFACES ? NONE : DEFAULT );

	SamplerState g_sUnitySampler < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( WRAP ); >;

	// Input declarations only give the compiler a texture format; the mount binds every slot at runtime.
	CreateInputTexture2D( TextureColor, Srgb, 8, "", "_color", "Unity,10/10", Default4( 1.0, 1.0, 1.0, 1.0 ) );
	CreateInputTexture2D( TextureNormal, Linear, 8, "", "_normal", "Unity,10/20", Default4( 0.5, 0.5, 1.0, 1.0 ) );
	CreateInputTexture2D( TextureEmission, Srgb, 8, "", "_emission", "Unity,10/30", Default3( 0.0, 0.0, 0.0 ) );
	CreateInputTexture2D( TextureMetalSmooth, Linear, 8, "", "_ms", "Unity,10/40", Default4( 0.0, 0.0, 0.0, 0.5 ) );
	CreateInputTexture2D( TextureSkinMask, Linear, 8, "", "_skin", "Unity,10/50", Default( 0.0 ) );
	CreateInputTexture2D( TextureHairMask, Linear, 8, "", "_hair", "Unity,10/60", Default( 0.0 ) );

	Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	Texture2D g_tNormal < Channel( RGBA, Box( TextureNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tEmission < Channel( RGB, Box( TextureEmission ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	Texture2D g_tMetalSmooth < Channel( RGBA, Box( TextureMetalSmooth ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tSkinMask < Channel( R, Box( TextureSkinMask ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tHairMask < Channel( R, Box( TextureHairMask ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	TextureAttribute( RepresentativeTexture, g_tColor );

	#define MATERIAL_ALPHA_TEXTURE g_tColor

	float4 g_vColorTint < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
	float4 g_vTexCoordScaleOffset < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
	float4 g_vNormalScaleOffset < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
	float g_flNormalStrength < Default( 1.0 ); >;
	float g_flNormalFlipY < Default( 0.0 ); >;
	float3 g_vEmissionColor < Default3( 0.0, 0.0, 0.0 ); >;
	float g_flMetallic < Default( 0.0 ); >;
	float g_flSmoothness < Default( 0.5 ); >;
	float g_flUseMetalSmoothMap < Default( 0.0 ); >;
	float3 g_vSkinColor < Default3( 1.0, 1.0, 1.0 ); >;
	float3 g_vHairColor < Default3( 1.0, 1.0, 1.0 ); >;
	float g_flUseCharacterMasks < Default( 0.0 ); >;

	// Unity's UnpackNormalmapRGorAG: x = r * a covers both DXT5nm (r = 1, x in a) and RGB maps (a = 1).
	float3 UnpackUnityNormal( float4 packed, float strength )
	{
		float2 xy = float2( packed.r * packed.a, packed.g ) * 2.0 - 1.0;
		xy.y = g_flNormalFlipY > 0.5 ? -xy.y : xy.y;
		xy *= strength;
		return float3( xy, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) );
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = i.vTextureCoords.xy * g_vTexCoordScaleOffset.xy + g_vTexCoordScaleOffset.zw;
		float2 uvN = i.vTextureCoords.xy * g_vNormalScaleOffset.xy + g_vNormalScaleOffset.zw;

		float4 tex = g_tColor.Sample( g_sUnitySampler, uv );
		float3 albedo = tex.rgb * g_vColorTint.rgb;
		if ( g_flUseCharacterMasks > 0.5 )
		{
			albedo = lerp( albedo, tex.rgb * g_vSkinColor, g_tSkinMask.Sample( g_sUnitySampler, uv ).r );
			albedo = lerp( albedo, tex.rgb * g_vHairColor, g_tHairMask.Sample( g_sUnitySampler, uv ).r );
		}

		float metallic = g_flMetallic;
		float smoothness = g_flSmoothness;
		if ( g_flUseMetalSmoothMap > 0.5 )
		{
			float4 ms = g_tMetalSmooth.Sample( g_sUnitySampler, uv );
			metallic = ms.r;
			smoothness = ms.a;
		}

		float3 normalTs = UnpackUnityNormal( g_tNormal.Sample( g_sUnitySampler, uvN ), g_flNormalStrength );

		Material m = Material::Init( i );
		m.Albedo = albedo;
		m.Normal = TransformNormal( normalTs, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
		m.Metalness = saturate( metallic );
		m.Roughness = saturate( 1.0 - smoothness );
		m.AmbientOcclusion = 1.0;
		m.Emission = g_tEmission.Sample( g_sUnitySampler, uv ).rgb * g_vEmissionColor;
		m.Opacity = tex.a * g_vColorTint.a;

		#if ( S_TRANSLUCENT )
			m.Opacity *= g_flOpacityScale;
		#endif

		return ShadingModelStandard::Shade( i, m );
	}
}
