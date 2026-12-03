using AssetsTools.NET;
using Sandbox;
using Sandbox.Mounting;

namespace SboxMounts.Unity;

/// <summary>Unity Texture2D -> s&box Texture. GPU block formats are passed through untouched.</summary>
public class UnityTextureLoader : ResourceLoader<UnityGameMount>
{
	readonly string _file;
	readonly long _pathId;

	public UnityTextureLoader( string file, long pathId )
	{
		_file = file;
		_pathId = pathId;
	}

	protected override object Load()
	{
		lock ( Host.Gate )
		{
			return Host.GetTexture( Host.File( _file ), _pathId );
		}
	}
}

public static class UnityTextures
{
	/// <summary>Build a texture from a Texture2D base field. Caller holds the mount's Gate.</summary>
	public static Texture? Create( UnityGameMount host, AssetTypeValueField tex, string name, bool normalMap = false )
	{
		var width = tex["m_Width"].AsInt;
		var height = tex["m_Height"].AsInt;
		var unityFormat = tex["m_TextureFormat"].AsInt;
		var mipCount = Math.Max( 1, tex["m_MipCount"].AsInt );

		byte[] data = tex["image data"].AsByteArray ?? [];
		var stream = tex["m_StreamData"];
		if ( data.Length == 0 && !stream.IsDummy && !string.IsNullOrEmpty( stream["path"].AsString ) )
			data = host.ReadStreamed( stream["path"].AsString, (long)stream["offset"].AsULong, stream["size"].AsUInt );

		if ( width <= 0 || height <= 0 || data.Length == 0 )
			return null;

		// Unity desktop normal maps are DXT5nm (X in alpha, Y in green). s&box wants RGB tangent-space normals,
		// so using them as-is gives broken lighting. Skip until a BC3 decode + repack is added.
		if ( normalMap && unityFormat == 12 )
			throw new NotSupportedException( $"{name}: DXT5nm normal maps need repacking (not implemented yet)" );

		ImageFormat format;
		switch ( unityFormat )
		{
			case 10: format = ImageFormat.DXT1; break;   // DXT1 / BC1
			case 12: format = ImageFormat.DXT5; break;   // DXT5 / BC3
			case 24: format = ImageFormat.BC6H; break;   // BC6H
			case 25: format = ImageFormat.BC7; break;    // BC7
			case 26: format = ImageFormat.ATI1N; break;  // BC4
			case 27: format = ImageFormat.ATI2N; break;  // BC5
			case 4: format = ImageFormat.RGBA8888; break; // RGBA32
			case 14: format = ImageFormat.BGRA8888; break; // BGRA32
			case 5: // ARGB32 -> RGBA
				data = Swizzle( data, 4, [1, 2, 3, 0] ); format = ImageFormat.RGBA8888; break;
			case 3: // RGB24 -> RGBA
				data = Expand( data, 3, [0, 1, 2] ); format = ImageFormat.RGBA8888; break;
			case 1: // Alpha8 -> white with alpha
				data = AlphaToRgba( data ); format = ImageFormat.RGBA8888; break;
			default:
				// Crunched (28/29/64/65), ETC/ASTC (mobile), RGB565 etc: not decoded yet
				throw new NotSupportedException( $"{name}: Unity texture format {unityFormat} isn't supported yet" );
		}

		// Unity stores the mip chain largest-first; s&box wants it smallest-first (the engine's own DDS loader
		// reverses DDS chains the same way). Passing Unity's order through gave scrambled, grey-looking atlases.
		// If the sizes don't match, keep mip 0 only.
		var full = MipChainSize( width, height, mipCount, format );
		var top = MipChainSize( width, height, 1, format );
		var builder = Texture.Create( width, height, format ).WithName( name );
		if ( mipCount > 1 && data.Length >= full && full > 0 )
			builder = builder.WithData( ReverseMips( data, width, height, mipCount, format ), full ).WithMips( mipCount );
		else if ( data.Length >= top )
			builder = builder.WithData( data, top );
		else
			throw new InvalidDataException( $"{name}: {data.Length} bytes is less than one {width}x{height} mip ({top})" );

		// Bytes go up untouched. Unity stores row 0 = bottom and samples v=0 there; s&box samples v=0 at row 0 too,
		// so pass-through data needs pass-through UVs (no V flip in the mesh loader).
		return builder.WithStaticUsage().Finish();
	}

	/// <summary>Largest-first mip chain (Unity, DDS) to smallest-first (s&box).</summary>
	static byte[] ReverseMips( byte[] data, int width, int height, int mips, ImageFormat format )
	{
		var total = MipChainSize( width, height, mips, format );
		var result = new byte[total];
		for ( int m = 0, src = 0; m < mips; m++ )
		{
			var size = MipChainSize( Math.Max( 1, width >> m ), Math.Max( 1, height >> m ), 1, format );
			Buffer.BlockCopy( data, src, result, total - (src + size), size );
			src += size;
		}
		return result;
	}

	static int MipChainSize( int w, int h, int mips, ImageFormat format )
	{
		var block = format is ImageFormat.DXT1 or ImageFormat.ATI1N ? 8
			: format is ImageFormat.DXT5 or ImageFormat.BC7 or ImageFormat.BC6H or ImageFormat.ATI2N ? 16 : 0;
		var total = 0;
		for ( var m = 0; m < mips; m++ )
		{
			var mw = Math.Max( 1, w >> m );
			var mh = Math.Max( 1, h >> m );
			total += block > 0 ? ((mw + 3) / 4) * ((mh + 3) / 4) * block : mw * mh * 4;
		}
		return total;
	}

	static byte[] Swizzle( byte[] src, int bpp, int[] order )
	{
		var dst = new byte[src.Length];
		for ( var i = 0; i + bpp <= src.Length; i += bpp )
			for ( var c = 0; c < bpp; c++ )
				dst[i + c] = src[i + order[c]];
		return dst;
	}

	static byte[] Expand( byte[] src, int bpp, int[] order )
	{
		var pixels = src.Length / bpp;
		var dst = new byte[pixels * 4];
		for ( var p = 0; p < pixels; p++ )
		{
			for ( var c = 0; c < 3; c++ ) dst[p * 4 + c] = src[p * bpp + order[c]];
			dst[p * 4 + 3] = 255;
		}
		return dst;
	}

	static byte[] AlphaToRgba( byte[] src )
	{
		var dst = new byte[src.Length * 4];
		for ( var p = 0; p < src.Length; p++ )
		{
			dst[p * 4] = dst[p * 4 + 1] = dst[p * 4 + 2] = 255;
			dst[p * 4 + 3] = src[p];
		}
		return dst;
	}
}
