// Unity unlit surface for the s&box Unity mount: URP/Unlit, Unlit/Color, Unlit/Texture and Synty's unlit graphs.
// colour = colour map * tint (+ emission map * emission colour), no lighting; alpha = map alpha * tint alpha.
// Blending comes from features: F_TRANSLUCENT (alpha), plus F_ADDITIVE_BLEND for Unity's additive mode.
// Colours arrive from C# already in linear space.

HEADER
{
	Description = "Unity mount: unlit (URP Unlit)";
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

	CreateInputTexture2D( TextureColor, Srgb, 8, "", "_color", "Unity,10/10", Default4( 1.0, 1.0, 1.0, 1.0 ) );
	CreateInputTexture2D( TextureEmission, Srgb, 8, "", "_emission", "Unity,10/30", Default3( 0.0, 0.0, 0.0 ) );
	Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	Texture2D g_tEmission < Channel( RGB, Box( TextureEmission ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	TextureAttribute( RepresentativeTexture, g_tColor );

	float4 g_vColorTint < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
	float4 g_vTexCoordScaleOffset < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
	float3 g_vEmissionColor < Default3( 0.0, 0.0, 0.0 ); >;

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float2 uv = i.vTextureCoords.xy * g_vTexCoordScaleOffset.xy + g_vTexCoordScaleOffset.zw;
		float4 tex = g_tColor.Sample( g_sUnitySampler, uv );
		float4 color = float4( tex.rgb * g_vColorTint.rgb, tex.a * g_vColorTint.a );
		color.rgb += g_tEmission.Sample( g_sUnitySampler, uv ).rgb * g_vEmissionColor;

		#if ( S_TRANSLUCENT )
			color.a *= g_flOpacityScale;
		#endif

		#if ( S_ALPHA_TEST )
			clip( color.a - g_flAlphaTestReference );
			color.a = 1.0;
		#endif

		if ( DepthNormals::WantsDepthNormals() )
			return DepthNormals::Output( normalize( i.vNormalWs ), 1.0, color.a );

		float3 positionWs = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
		#if ( S_TRANSLUCENT && S_ADDITIVE_BLEND )
			color.a *= Fog::Transmittance( positionWs, i.vPositionSs.xy );
		#else
			if ( g_bFogEnabled )
				color.rgb = Fog::Apply( positionWs, i.vPositionSs.xy, color.rgb );
		#endif

		#if ( !S_TRANSLUCENT && !S_ALPHA_TEST )
			color.a = 1.0;
		#endif
		return color;
	}
}
