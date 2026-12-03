// The Paradox Project's cel look: a port of the game's own screen pass (Assets/Paradox/Art/CellShading/
// CellShadeTrial.shader, the "Cell Shade Trial" full-screen renderer feature on PC_Renderer, material
// CellShadeTrial_B). Drawn by ParadoxCellShade after the opaque pass, on the linear HDR scene colour, like
// Unity's BeforeRenderingTransparents injection.
//  1. Bands: luminance snapped to soft steps a fixed number of exposure stops apart (log2), hue kept;
//     bright emissives and near-black fade out of the banding.
//  2. Ink: depth silhouettes (Laplacian of inverse depth) and normal creases, darkening the surface, fading
//     with distance.
//  3. Rim: a light edge on vertical surfaces near the camera.
// Distances are in s&box units (inches): Unity metres x 39.37.

HEADER
{
	Description = "Paradox Project cel shading (screen pass)";
}

MODES
{
	Default();
	Forward();
}

COMMON
{
	#include "postprocess/shared.hlsl"
}

struct VertexInput
{
	float3 position : POSITION < Semantic( PosXyz ); >;
};

struct PixelInput
{
	float4 position : SV_Position;
};

VS
{
	PixelInput MainVs( VertexInput input )
	{
		PixelInput output;
		output.position = float4( input.position.xy, 0, 1 );
		return output;
	}
}

PS
{
	#include "postprocess/common.hlsl"
	#include "common/classes/Depth.hlsl"
	#include "common/classes/Normals.hlsl"

	Texture2D SceneColor < Attribute( "ColorBuffer" ); SrgbRead( true ); >;

	float BandStops < Attribute( "BandStops" ); Default( 0.6 ); >;
	float BandSoftness < Attribute( "BandSoftness" ); Default( 0.16 ); >;
	float BandStrength < Attribute( "BandStrength" ); Default( 0.6 ); >;
	float EmissiveCutoff < Attribute( "EmissiveCutoff" ); Default( 1.1 ); >;
	float Saturation < Attribute( "Saturation" ); Default( 1.1 ); >;

	float EdgeStrength < Attribute( "EdgeStrength" ); Default( 0.6 ); >;
	float EdgeInk < Attribute( "EdgeInk" ); Default( 0.15 ); >;
	float EdgePixels < Attribute( "EdgePixels" ); Default( 1 ); >;
	float EdgeDepth < Attribute( "EdgeDepth" ); Default( 0.03 ); >;
	float EdgeNormal < Attribute( "EdgeNormal" ); Default( 0.45 ); >;
	float EdgeFadeStart < Attribute( "EdgeFadeStart" ); Default( 708.66 ); >;
	float EdgeFadeEnd < Attribute( "EdgeFadeEnd" ); Default( 1771.65 ); >;

	float RimStrength < Attribute( "RimStrength" ); Default( 0.08 ); >;
	float RimPower < Attribute( "RimPower" ); Default( 4 ); >;
	float RimDistance < Attribute( "RimDistance" ); Default( 393.7 ); >;

	float Luma( float3 c ) { return dot( c, float3( 0.2126, 0.7152, 0.0722 ) ); }

	float InvDepth( float2 pixel )
	{
		return 1.0 / max( Depth::GetLinear( pixel ), 0.0001 );
	}

	// Ink at a given width: depth silhouettes (Laplacian of inverse depth, zero on planes) and normal creases.
	float EdgeAt( float2 pixel, float eye, float3 n, float step )
	{
		float2 pL = pixel - float2( step, 0 ), pR = pixel + float2( step, 0 );
		float2 pD = pixel - float2( 0, step ), pU = pixel + float2( 0, step );

		float ic = 1.0 / max( eye, 0.0001 );
		float lap = abs( InvDepth( pL ) + InvDepth( pR ) + InvDepth( pD ) + InvDepth( pU ) - 4.0 * ic ) / ic;
		float depthEdge = smoothstep( EdgeDepth, EdgeDepth * 2.0, lap );

		float crease = 1.0 - min( min( dot( n, Normals::Sample( int2( pL ) ) ), dot( n, Normals::Sample( int2( pR ) ) ) ),
		                          min( dot( n, Normals::Sample( int2( pD ) ) ), dot( n, Normals::Sample( int2( pU ) ) ) ) );
		float normalEdge = smoothstep( EdgeNormal, EdgeNormal * 1.6, crease );

		return max( depthEdge, normalEdge );
	}

	float4 MainPs( PixelInput input ) : SV_Target0
	{
		float2 pixel = input.position.xy;
		float2 uv = CalculateViewportUv( pixel );
		float4 original = SceneColor.Sample( g_sPointClamp, uv );
		float3 col = original.rgb;

		float eye = Depth::GetLinear( pixel );
		if ( eye >= g_flFarPlane * 0.99 )
			return original; // sky

		// ---- 1. Bands -------------------------------------------------------------------
		float L = Luma( col );
		float x = log2( max( L, 0.0001 ) ) / BandStops;
		float s = BandSoftness;
		float q = floor( x ) + smoothstep( 0.5 - s, 0.5 + s, frac( x ) );
		float Lq = exp2( q * BandStops );
		float emissiveKeep = 1.0 - smoothstep( EmissiveCutoff, EmissiveCutoff * 1.8, L );
		float darkKeep = smoothstep( 0.002, 0.02, L );
		float k = BandStrength * emissiveKeep * darkKeep;
		float3 banded = col * ( Lq / max( L, 0.0001 ) );
		col = lerp( col, banded, k );
		float lumaNow = Luma( col );
		col = lerp( lumaNow.xxx, col, lerp( 1.0, Saturation, emissiveKeep ) );

		// ---- 2. Ink lines ---------------------------------------------------------------
		// Width in pixels can be fractional: blend the edges found at the two whole-pixel widths around it
		// (below one pixel, fade the one-pixel edge), so EdgePixels 1.2 is a little heavier than 1.
		float3 n = Normals::Sample( int2( pixel ) );
		float width = max( EdgePixels * ( g_vViewportSize.y / 1080.0 ), 0.25 );
		float lo = max( floor( width ), 1.0 );
		float edge = EdgeAt( pixel, eye, n, lo );
		if ( width < 1.0 )
			edge *= width;
		else if ( frac( width ) > 0.01 )
			edge = lerp( edge, EdgeAt( pixel, eye, n, lo + 1.0 ), frac( width ) );
		edge *= 1.0 - smoothstep( EdgeFadeStart, EdgeFadeEnd, eye );
		edge *= emissiveKeep;
		col *= lerp( 1.0, EdgeInk, saturate( edge * EdgeStrength ) );

		// ---- 3. Rim ---------------------------------------------------------------------
		if ( RimStrength > 0.001 )
		{
			float3 posWs = Depth::GetWorldPosition( pixel );
			float3 v = normalize( g_vCameraPositionWs - posWs );
			float rim = pow( 1.0 - saturate( dot( n, v ) ), RimPower );
			rim *= 1.0 - abs( n.z ); // not floors or ceilings (z is up)
			rim *= 1.0 - smoothstep( RimDistance * 0.6, RimDistance, eye );
			col += col * rim * RimStrength * 1.5;
		}

		return float4( col, original.a );
	}
}
