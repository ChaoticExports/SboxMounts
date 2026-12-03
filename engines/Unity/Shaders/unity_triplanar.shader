// Unity world-space triplanar surface for the s&box Unity mount, matching what Synty's "PolygonShader" graph computes:
//   colour = saturate( (1 - intensity) + triplanar(top / side / bottom) ) * base map * tint
//   blend weights = pow( |n| * (1, topToSide, 1), fade ), normalised; top above the horizon, bottom below
//   normal = triplanar normal maps (whiteout blend) when enabled, else the UV normal map, else the vertex normal
// Projection runs in Unity's frame (metres, Y up), rebuilt from s&box world space: s&box = (uz, -ux, uy) * 39.37.
// Every flag is a float so one compiled shader serves every material. Colours arrive from C# in linear space.

HEADER
{
	Description = "Unity mount: world triplanar (Synty PolygonShader)";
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
	StaticCombo( S_RENDER_BACKFACES, F_RENDER_BACKFACES, Sys( ALL ) );

	#include "common/pixel.hlsl"

	BoolAttribute( DoNotCastShadows, F_DO_NOT_CAST_SHADOWS ? true : false );
	BoolAttribute( renderbackfaces, F_RENDER_BACKFACES ? true : false );
	RenderState( CullMode, F_RENDER_BACKFACES ? NONE : DEFAULT );

	SamplerState g_sUnitySampler < Filter( ANISOTROPIC ); MaxAniso( 8 ); AddressU( WRAP ); AddressV( WRAP ); >;

	CreateInputTexture2D( TextureColor, Srgb, 8, "", "_color", "Unity,10/10", Default4( 1.0, 1.0, 1.0, 1.0 ) );
	CreateInputTexture2D( TextureNormal, Linear, 8, "", "_normal", "Unity,10/20", Default4( 0.5, 0.5, 1.0, 1.0 ) );
	Texture2D g_tColor < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	Texture2D g_tNormal < Channel( RGBA, Box( TextureNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tTriTop < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	Texture2D g_tTriSide < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	Texture2D g_tTriBottom < Channel( RGBA, Box( TextureColor ), Srgb ); OutputFormat( BC7 ); SrgbRead( true ); >;
	Texture2D g_tTriNormalTop < Channel( RGBA, Box( TextureNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tTriNormalSide < Channel( RGBA, Box( TextureNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	Texture2D g_tTriNormalBottom < Channel( RGBA, Box( TextureNormal ), Linear ); OutputFormat( BC7 ); SrgbRead( false ); >;
	TextureAttribute( RepresentativeTexture, g_tColor );

	float4 g_vColorTint < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
	float4 g_vTexCoordScaleOffset < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
	float4 g_vNormalScaleOffset < Default4( 1.0, 1.0, 0.0, 0.0 ); >;
	float g_flUseBaseTexture < Default( 0.0 ); >;
	float g_flUseNormalTexture < Default( 0.0 ); >;
	float g_flNormalStrength < Default( 1.0 ); >;
	float g_flNormalFlipY < Default( 0.0 ); >;
	float g_flMetallic < Default( 0.0 ); >;
	float g_flSmoothness < Default( 0.2 ); >;

	float g_flUseTriplanar < Default( 0.0 ); >;
	float g_flUseTriplanarNormals < Default( 0.0 ); >;
	float g_flTriIntensity < Default( 1.0 ); >;
	float g_flTriFade < Default( 50.0 ); >;        // already remapped 0..1 -> 0.1..50
	float g_flTriTopToSide < Default( 1.0 ); >;    // already remapped 0..1 -> 0.25..4
	float g_flTriNormalStrength < Default( 1.0 ); >;
	// xy = tiling per metre (Synty multiplies its tiling by 0.01), zw = offset
	float4 g_vTriTop < Default4( 0.01, 0.01, 0.0, 0.0 ); >;
	float4 g_vTriSide < Default4( 0.01, 0.01, 0.0, 0.0 ); >;
	float4 g_vTriBottom < Default4( 0.01, 0.01, 0.0, 0.0 ); >;
	float4 g_vTriNormalTop < Default4( 0.01, 0.01, 0.0, 0.0 ); >;
	float4 g_vTriNormalSide < Default4( 0.01, 0.01, 0.0, 0.0 ); >;
	float4 g_vTriNormalBottom < Default4( 0.01, 0.01, 0.0, 0.0 ); >;

	float2 UnpackXY( float4 packed, float strength )
	{
		float2 xy = float2( packed.r * packed.a, packed.g ) * 2.0 - 1.0;
		xy.y = g_flNormalFlipY > 0.5 ? -xy.y : xy.y;
		return xy * strength;
	}

	float3 UnpackUnityNormal( float4 packed, float strength )
	{
		float2 xy = UnpackXY( packed, strength );
		return float3( xy, sqrt( saturate( 1.0 - dot( xy, xy ) ) ) );
	}

	float4 MainPs( PixelInput i ) : SV_Target0
	{
		float3 positionWs = i.vPositionWithOffsetWs + g_vHighPrecisionLightingOffsetWs.xyz;
		float3 n = normalize( i.vNormalWs );
		// s&box (x, y, z) = Unity (z, -x, y) * 39.37
		float3 p = float3( -positionWs.y, positionWs.z, positionWs.x ) / 39.3701;
		float3 nu = float3( -n.y, n.z, n.x );

		// Normalise by the largest axis before the pow: a fade of 50 would underflow 0.6^50 to zero on every axis.
		float3 w = abs( nu ) * float3( 1.0, g_flTriTopToSide, 1.0 );
		w /= max( max( w.x, w.y ), max( w.z, 1e-5 ) );
		w = pow( w, max( g_flTriFade, 0.001 ) );
		w /= dot( w, 1.0 ); // the largest axis is 1, so the sum is at least 1
		bool top = nu.y >= 0.0;

		float2 uvX = p.zy, uvY = p.xz, uvZ = p.xy;

		float3 albedo = 1.0;
		if ( g_flUseTriplanar > 0.5 )
		{
			float4 vt = top ? g_vTriTop : g_vTriBottom;
			float3 tri = g_tTriSide.Sample( g_sUnitySampler, uvX * g_vTriSide.xy + g_vTriSide.zw ).rgb * w.x
				+ ( top ? g_tTriTop.Sample( g_sUnitySampler, uvY * vt.xy + vt.zw ).rgb : g_tTriBottom.Sample( g_sUnitySampler, uvY * vt.xy + vt.zw ).rgb ) * w.y
				+ g_tTriSide.Sample( g_sUnitySampler, uvZ * g_vTriSide.xy + g_vTriSide.zw ).rgb * w.z;
			albedo = saturate( ( 1.0 - g_flTriIntensity ) + tri );
		}

		float2 uv = i.vTextureCoords.xy * g_vTexCoordScaleOffset.xy + g_vTexCoordScaleOffset.zw;
		float4 baseTex = g_tColor.Sample( g_sUnitySampler, uv );
		if ( g_flUseBaseTexture > 0.5 )
			albedo *= baseTex.rgb;
		albedo *= g_vColorTint.rgb;

		Material m = Material::Init( i );
		m.Albedo = albedo;
		m.Metalness = saturate( g_flMetallic );
		m.Roughness = saturate( 1.0 - g_flSmoothness );
		m.AmbientOcclusion = 1.0;
		m.Opacity = 1.0;

		if ( g_flUseTriplanarNormals > 0.5 )
		{
			float4 vn = top ? g_vTriNormalTop : g_vTriNormalBottom;
			float2 tX = UnpackXY( g_tTriNormalSide.Sample( g_sUnitySampler, uvX * g_vTriNormalSide.xy + g_vTriNormalSide.zw ), g_flTriNormalStrength );
			float4 py = top ? g_tTriNormalTop.Sample( g_sUnitySampler, uvY * vn.xy + vn.zw ) : g_tTriNormalBottom.Sample( g_sUnitySampler, uvY * vn.xy + vn.zw );
			float2 tY = UnpackXY( py, g_flTriNormalStrength );
			float2 tZ = UnpackXY( g_tTriNormalSide.Sample( g_sUnitySampler, uvZ * g_vTriNormalSide.xy + g_vTriNormalSide.zw ), g_flTriNormalStrength );
			// Whiteout blend: perturb the surface normal in each projection plane, then weight.
			float3 nX = float3( tX + nu.zy, nu.x );
			float3 nY = float3( tY + nu.xz, nu.y );
			float3 nZ = float3( tZ + nu.xy, nu.z );
			float3 blended = normalize( nX.zyx * w.x + nY.xzy * w.y + nZ.xyz * w.z );
			m.Normal = float3( blended.z, -blended.x, blended.y ); // back to s&box
		}
		else if ( g_flUseNormalTexture > 0.5 )
		{
			float2 uvN = i.vTextureCoords.xy * g_vNormalScaleOffset.xy + g_vNormalScaleOffset.zw;
			float3 normalTs = UnpackUnityNormal( g_tNormal.Sample( g_sUnitySampler, uvN ), g_flNormalStrength );
			m.Normal = TransformNormal( normalTs, i.vNormalWs, i.vTangentUWs, i.vTangentVWs );
		}

		return ShadingModelStandard::Shade( i, m );
	}
}
