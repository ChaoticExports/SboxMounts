// Unity foliage surface for the s&box Unity mount, matching what Synty's "Foliage" graph computes (no wind yet):
//   leaf where vertex colour blue > 0.5, else trunk; each part has its own map, tiling/offset, normal map and
//   smoothness/metallic
//   colour = map * (base colour varied by two world-space noise fields toward the noise colours), or the map alone
//   when colour noise is off; alpha = map alpha, cut at the material's threshold
// Noise runs in Unity's frame (metres), rebuilt from s&box world space: s&box = (uz, -ux, uy) * 39.37.
// Colours arrive from C# in linear space.

HEADER
{
	Description = "Unity mount: foliage (Synty Foliage)";
	Version = 1;
}

FEATURES
{
	#include "common/features.hlsl"
	Feature( F_ALPHA_TEST, 0..1, "Rendering" );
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
	float4 vColor : COLOR0 < Semantic( Color ); >;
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
		o.vVertexColor = i.vColor; // raw, as Unity's Vertex Color node gives it
		return FinalizeVertex( o );
	}
}

PS
{
	StaticCombo( S_ALPHA_TEST, F_ALPHA_TEST, Sys( ALL ) );
	StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );

	#include "common/pixel.hlsl"

	BoolAttribute( DoNotCastShadows, F_DO_NOT_CAST_SHADOWS ? true : false );
	BoolAttribute( renderbackfaces, F_RENDER_BACKFACES ? true : false );
	RenderState( CullMode, F_RENDER_BACKFACES ? NONE : DEFAULT );

	SamplerState g_sUnitySampler < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( WRAP ); >;

	CreateInputTexture2D( TextureColor, Srgb, 8, "", "_color", "Unity,10/10", Default4( 1.0, 1.0, 1.0, 1.0 ) );
	CreateInputTexture2D( TextureNormal, Linear, 8, "", "_normal", "Unity,10/20", Default4( 0.5, 0.5, 1.0, 1.0 ) );
	Texture2D g_tLeaf < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	Texture2D g_tTrunk < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	Texture2D g_tLeafNormal < Channel( RGBA, Box( TextureNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tTrunkNormal < Channel( RGBA, Box( TextureNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	TextureAttribute( RepresentativeTexture, g_tLeaf );
	#define MATERIAL_ALPHA_TEXTURE g_tLeaf

	float4 g_vLeafST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
	float4 g_vTrunkST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
	float4 g_vLeafNormalST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
	float4 g_vTrunkNormalST < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
	float3 g_vLeafBaseColor < Default3( 1.0, 1.0, 1.0 ); >;
	float3 g_vLeafNoiseColor < Default3( 1.0, 1.0, 1.0 ); >;
	float3 g_vLeafNoiseLargeColor < Default3( 1.0, 1.0, 1.0 ); >;
	float3 g_vTrunkBaseColor < Default3( 1.0, 1.0, 1.0 ); >;
	float3 g_vTrunkNoiseColor < Default3( 1.0, 1.0, 1.0 ); >;
	float g_flUseColorNoise < Default( 1.0 ); >;
	float g_flLeafFlatColor < Default( 0.0 ); >;
	float g_flTrunkFlatColor < Default( 0.0 ); >;
	float g_flNoiseSmallFreq < Default( 0.78 ); >;
	float g_flNoiseLargeFreq < Default( 0.68 ); >;
	float g_flUseLeafNormal < Default( 0.0 ); >;
	float g_flUseTrunkNormal < Default( 0.0 ); >;
	float g_flLeafNormalStrength < Default( 0.5 ); >;
	float g_flTrunkNormalStrength < Default( 0.5 ); >;
	float g_flNormalFlipY < Default( 0.0 ); >;
	float g_flLeafSmoothness < Default( 0.2 ); >;
	float g_flTrunkSmoothness < Default( 0.2 ); >;
	float g_flLeafMetallic < Default( 0.0 ); >;
	float g_flTrunkMetallic < Default( 0.0 ); >;

	float NoiseRandom( float2 uv ) { return frac( sin( dot( uv, float2( 12.9898, 78.233 ) ) ) * 43758.5453 ); }

	float ValueNoise( float2 uv )
	{
		float2 c = floor( uv ), f = frac( uv );
		f = f * f * ( 3.0 - 2.0 * f );
		float bottom = lerp( NoiseRandom( c ), NoiseRandom( c + float2( 1, 0 ) ), f.x );
		float top = lerp( NoiseRandom( c + float2( 0, 1 ) ), NoiseRandom( c + float2( 1, 1 ) ), f.x );
		return lerp( bottom, top, f.y );
	}

	// Three-octave value noise, the same shape as Shader Graph's Simple Noise node
	float SimpleNoise( float2 uv, float scale )
	{
		float t = 0.0;
		[unroll] for ( int o = 0; o < 3; o++ )
		{
			float freq = pow( 2.0, (float)o );
			float amp = pow( 0.5, (float)( 3 - o ) );
			t += ValueNoise( uv * scale / freq ) * amp;
		}
		return t;
	}

	// Shader Graph's Contrast node around its linear-space midpoint
	float Contrast( float x, float c ) { float mid = pow( 0.5, 2.2 ); return ( x - mid ) * c + mid; }

	float3 UnpackUnityNormal( float4 packed, float strength )
	{
		float2 xy = float2( packed.r * packed.a, packed.g ) * 2.0 - 1.0;
		xy.y = g_flNormalFlipY > 0.5 ? -xy.y : xy.y;
		xy *= strength;
		return float3( xy, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) );
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		bool leaf = i.vVertexColor.b > 0.5;
		float2 uvIn = i.vTextureCoords.xy;
		float4 tex = leaf ? g_tLeaf.Sample( g_sUnitySampler, uvIn * g_vLeafST.xy + g_vLeafST.zw )
			: g_tTrunk.Sample( g_sUnitySampler, uvIn * g_vTrunkST.xy + g_vTrunkST.zw );

		float3 positionWs = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
		float2 noiseUv = float2( -positionWs.y, positionWs.x ) / 39.3701 * 0.5; // Unity (x, z) * 0.5
		float small = saturate( Contrast( SimpleNoise( noiseUv, g_flNoiseSmallFreq ), 2.0 ) );
		float large = saturate( Contrast( SimpleNoise( noiseUv, g_flNoiseLargeFreq ), 4.0 ) );

		float3 albedo;
		if ( leaf )
		{
			float3 tint = lerp( lerp( g_vLeafNoiseColor, g_vLeafBaseColor, small ), g_vLeafNoiseLargeColor, large );
			if ( g_flUseColorNoise <= 0.5 ) tint = g_vLeafBaseColor;
			albedo = g_flLeafFlatColor > 0.5 ? tint : ( g_flUseColorNoise > 0.5 ? tex.rgb * tint : tex.rgb );
		}
		else
		{
			float3 tint = lerp( g_vTrunkNoiseColor, g_vTrunkBaseColor, small );
			albedo = g_flTrunkFlatColor > 0.5 ? tint : ( g_flUseColorNoise > 0.5 ? tex.rgb * tint : tex.rgb );
		}

		Material m = Material::Init( i );
		m.Albedo = albedo;
		m.Metalness = saturate( leaf ? g_flLeafMetallic : g_flTrunkMetallic );
		m.Roughness = saturate( 1.0 - ( leaf ? g_flLeafSmoothness : g_flTrunkSmoothness ) );
		m.AmbientOcclusion = 1.0;
		m.Opacity = tex.a;

		if ( leaf ? g_flUseLeafNormal > 0.5 : g_flUseTrunkNormal > 0.5 )
		{
			float4 st = leaf ? g_vLeafNormalST : g_vTrunkNormalST;
			float4 packed = leaf ? g_tLeafNormal.Sample( g_sUnitySampler, uvIn * st.xy + st.zw ) : g_tTrunkNormal.Sample( g_sUnitySampler, uvIn * st.xy + st.zw );
			float3 normalTs = UnpackUnityNormal( packed, leaf ? g_flLeafNormalStrength : g_flTrunkNormalStrength );
			m.Normal = TransformNormal( normalTs, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
		}

		#if ( S_RENDER_BACKFACES )
			if ( !i.face ) m.Normal = -m.Normal;
		#endif

		return ShadingModelStandard::Shade( i, m );
	}
}
