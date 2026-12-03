using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Sandbox;

namespace SboxMounts.Unity;

/// <summary>
/// Unity Material -> s&box material. Each Unity shader family maps onto one of the mount's own shaders
/// (engines/Unity/Shaders, compiled by tools/compile-shaders.ps1 and deployed to the mount's Assets\shaders):
/// <list type="bullet">
/// <item><c>unity_lit</c>: URP/Lit, Synty Generic_* and anything unknown. Emission, DXT5nm normals, metallic/smoothness
/// map, Synty skin/hair masks.</item>
/// <item><c>unity_unlit</c>: URP/Unlit, Unlit/*, unlit particles.</item>
/// <item><c>unity_triplanar</c>: Synty PolygonShader (world triplanar rock, plus base/normal textures).</item>
/// <item><c>unity_foliage</c>: Synty Foliage (leaf/trunk by vertex colour, colour noise; no wind yet).</item>
/// </list>
/// If a compiled shader is missing (not deployed), the material falls back to the stock complex.shader approximation.
/// Unity stores material colours in gamma space; they go to our shaders converted to linear, as Unity does.
/// Transparent materials (URP _Surface 1, or a render queue of 3000+) turn on F_TRANSLUCENT; _AlphaClip turns on
/// F_ALPHA_TEST; _Cull 0 turns on F_RENDER_BACKFACES.
/// </summary>
public static class UnityMaterials
{
	// Standard/URP/HDRP names first, then Synty POLYGON ("Synty/Generic_*": _Albedo_Map) and Sidekick
	// ("Sidekick_ShaderGraph": _ColorMap, a small palette texture the UVs index into).
	static readonly string[] ColorTextures = ["_BaseMap", "_MainTex", "_BaseColorMap", "_Albedo", "_MainTexture", "_Albedo_Map", "_ColorMap", "_Base_Texture", "_Texture_Map", "_Main_Texture"];
	static readonly string[] NormalTextures = ["_BumpMap", "_NormalMap", "_Normal", "_Normal_Map", "_Normal_Texture"];
	static readonly string[] EmissionTextures = ["_Emission_Map", "_EmissionMap", "_Emissive_Map", "_Emission_Texture", "_Emission"];
	static readonly string[] EmissionColors = ["_Emission_Color", "_EmissionColor", "_Emissive_Color", "_Emission_Color_Tint"];
	static readonly string[] Tints = ["_BaseColor", "_Color", "_MainColor", "_Color_Tint", "_TintColor"];

	const string LitShader = "shaders/unity_lit.shader";
	const string UnlitShader = "shaders/unity_unlit.shader";
	const string TriplanarShader = "shaders/unity_triplanar.shader";
	const string FoliageShader = "shaders/unity_foliage.shader";

	enum Kind { Lit, Unlit, Triplanar, Foliage }

	static Texture? _flatNormal;

	/// <summary>1x1 tangent-space "straight up" normal (128, 128, 255). Main thread.</summary>
	static Texture FlatNormal => _flatNormal.IsValid() ? _flatNormal! : (_flatNormal = Texture.Create( 1, 1, ImageFormat.RGBA8888 )
		.WithData( new byte[] { 128, 128, 255, 255 } )
		.Finish());

	/// <summary>Which of our shaders loaded, so a missing deploy falls back to complex.shader instead of an error material.</summary>
	static readonly Dictionary<string, bool> ShaderAvailable = new();

	/// <summary>Materials on our shaders, so <c>unity_normal_flip_y</c> can update them live. Main thread.</summary>
	static readonly List<WeakReference<Material>> CustomMaterials = new();

	/// <summary>
	/// The mesh loader converts Unity's left-handed frame, so tangent-space green may need flipping. 0 until a
	/// normal-mapped wall has been checked in game; <c>unity_normal_flip_y 1</c> switches every loaded material.
	/// </summary>
	public static bool NormalFlipY { get; private set; }

	[ConCmd( "unity_normal_flip_y", Help = "Unity mount: flip the green channel of normal maps (0/1), applied to loaded materials" )]
	public static void SetNormalFlipY( int flip )
	{
		NormalFlipY = flip != 0;
		foreach ( var weak in CustomMaterials )
			if ( weak.TryGetTarget( out var m ) && m.IsValid() )
				m.Set( "g_flNormalFlipY", NormalFlipY ? 1f : 0f );
	}

	sealed class Props
	{
		public required string Name;
		public required string Shader;
		public required Kind Kind;
		public readonly Dictionary<string, Texture> Textures = new( StringComparer.Ordinal );
		/// <summary>Unity texture format per decoded property (12 = DXT5, i.e. DXT5nm for normal maps).</summary>
		public readonly Dictionary<string, int> Formats = new( StringComparer.Ordinal );
		public readonly Dictionary<string, (Vector2 Scale, Vector2 Offset)> Tiling = new( StringComparer.Ordinal );
		public readonly Dictionary<string, Color> Colors = new( StringComparer.Ordinal );
		public readonly Dictionary<string, float> Floats = new( StringComparer.Ordinal );
		public readonly HashSet<string> Keywords = new( StringComparer.Ordinal );
		public int Queue = -1;

		public float F( string name, float fallback ) => Floats.TryGetValue( name, out var v ) ? v : fallback;
		public bool On( string name, bool fallback = false ) => Floats.TryGetValue( name, out var v ) ? v >= 0.5f : fallback;
		public Color? C( params string[] names ) { foreach ( var n in names ) if ( Colors.TryGetValue( n, out var c ) ) return c; return null; }
		public string? FirstTexture( string[] names ) => names.FirstOrDefault( Textures.ContainsKey );
		public Texture? T( string? name ) => name is not null && Textures.TryGetValue( name, out var t ) ? t : null;
		public Vector4 ST( string? name ) => name is not null && Tiling.TryGetValue( name, out var t ) ? new Vector4( t.Scale.x, t.Scale.y, t.Offset.x, t.Offset.y ) : new Vector4( 1, 1, 0, 0 );

		/// <summary>URP/Synty transparent surface, or a custom queue in Unity's Transparent range (3000-4999).</summary>
		public bool Translucent => On( "_Surface" ) || Queue is >= 3000 and < 5000;
		public bool AlphaTest => On( "_AlphaClip" );
		public float Cutoff => Math.Clamp( F( "_Alpha_Clip_Threshold", F( "_Cutoff", 0.5f ) ), 0f, 1f );
	}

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

		var name = $"{host.Ident}_{props.Name}_{ptr.PathId}";
		var shader = props.Kind switch
		{
			Kind.Unlit => UnlitShader,
			Kind.Triplanar => TriplanarShader,
			Kind.Foliage => FoliageShader,
			_ => LitShader,
		};

		Material material;
		if ( IsAvailable( host, shader ) )
		{
			material = Material.Create( name, shader );
			switch ( props.Kind )
			{
				case Kind.Unlit: SetupUnlit( material, props ); break;
				case Kind.Triplanar: SetupTriplanar( material, props ); break;
				case Kind.Foliage: SetupFoliage( material, props ); break;
				default: SetupLit( material, props ); break;
			}
			material.Set( "g_flNormalFlipY", NormalFlipY ? 1f : 0f );
			CustomMaterials.Add( new WeakReference<Material>( material ) );
		}
		else
		{
			material = CreateComplex( name, props );
		}

		host.MaterialCache[key] = material;
		return material;
	}

	static bool IsAvailable( UnityGameMount host, string shader )
	{
		if ( ShaderAvailable.TryGetValue( shader, out var ok ) ) return ok;
		// Look for the compiled file in the mount's own folder (<sbox>\mounts\<Mount>\Assets\shaders). FileSystem.Mounted
		// doesn't list mount Assets (playtest 2026-12-03: every shader reported missing although deployed).
		var inProject = host.MountFileExists( $"Assets/{shader}_c" );
		var inMounted = FileSystem.Mounted.FileExists( shader + "_c" );
		ok = inProject || inMounted;
		ShaderAvailable[shader] = ok;
		if ( ok ) host.Info( $"{host.Title}: using {shader} (mount folder {inProject}, mounted fs {inMounted})" );
		else host.Warning( $"{host.Title}: {shader} isn't deployed (run tools/compile-shaders.ps1); using complex.shader for those materials" );
		return ok;
	}

	/// <summary>Forget shader availability and live materials when a mount shuts down. Main thread.</summary>
	internal static void Reset()
	{
		ShaderAvailable.Clear();
		CustomMaterials.Clear();
	}

	/// <summary>sRGB to linear per channel (alpha untouched), extended past 1 for HDR colours like Unity's GammaToLinearSpace.</summary>
	static Color Linear( Color c ) => new( ToLinear( c.r ), ToLinear( c.g ), ToLinear( c.b ), c.a );

	static float ToLinear( float v ) => v <= 0.04045f ? v / 12.92f : MathF.Pow( (v + 0.055f) / 1.055f, 2.4f );
	static Vector3 Rgb( Color c ) => new( c.r, c.g, c.b );

	static void SetBlending( Material material, Props p, bool castShadows = true, bool canBlend = true )
	{
		// unity_triplanar has no F_TRANSLUCENT: a transparent PolygonShader material renders opaque there.
		if ( p.Translucent && canBlend )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.SetFeature( "F_DO_NOT_CAST_SHADOWS", 1 );
			// URP _Blend: 0 alpha, 1 premultiply, 2 additive, 3 multiply. Additive is the one that reads wrong as alpha.
			if ( Math.Abs( p.F( "_Blend", 0 ) - 2f ) < 0.01f ) material.SetFeature( "F_ADDITIVE_BLEND", 1 );
			material.Set( "g_flOpacityScale", 1f );
		}
		else if ( p.AlphaTest )
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			material.Set( "g_flAlphaTestReference", p.Cutoff );
		}
		if ( !castShadows ) material.SetFeature( "F_DO_NOT_CAST_SHADOWS", 1 );
		// Unity Cull: 0 off, 1 front, 2 back
		if ( p.Floats.TryGetValue( "_Cull", out var cull ) ? cull < 0.5f : p.Shader.Contains( "DoubleSided", StringComparison.OrdinalIgnoreCase ) )
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
	}

	static void SetupLit( Material material, Props p )
	{
		var colorName = p.FirstTexture( ColorTextures );
		var normalName = p.FirstTexture( NormalTextures );
		var emissionName = p.FirstTexture( EmissionTextures );
		var tint = Linear( p.C( Tints ) ?? Color.White );

		material.Set( "g_tColor", p.T( colorName ) ?? Texture.White );
		material.Set( "g_vColorTint", new Vector4( tint.r, tint.g, tint.b, (p.C( Tints ) ?? Color.White).a ) );
		material.Set( "g_vTexCoordScaleOffset", p.ST( colorName ) );

		material.Set( "g_tNormal", p.T( normalName ) ?? FlatNormal );
		material.Set( "g_vNormalScaleOffset", p.ST( normalName ) );
		// Synty: _Normal_Amount (its graph default is 0, materials set 1); URP: _BumpScale.
		material.Set( "g_flNormalStrength", normalName is null ? 0f : p.F( "_Normal_Amount", p.F( "_BumpScale", 1f ) ) );

		// Synty graphs gate emission on _Enable_Emission; URP Lit on the _EMISSION keyword.
		var emissive = p.Floats.ContainsKey( "_Enable_Emission" ) ? p.On( "_Enable_Emission" )
			: p.Keywords.Contains( "_EMISSION" ) || p.Shader.StartsWith( "Synty/", StringComparison.Ordinal ) && emissionName is not null;
		var emissionColor = emissive ? Linear( p.C( EmissionColors ) ?? (emissionName is not null ? Color.White : Color.Black) ) : Color.Black;
		material.Set( "g_tEmission", p.T( emissionName ) ?? Texture.White );
		material.Set( "g_vEmissionColor", Rgb( emissionColor ) );

		material.Set( "g_flMetallic", Math.Clamp( p.F( "_Metallic", 0f ), 0f, 1f ) );
		material.Set( "g_flSmoothness", Math.Clamp( p.F( "_Smoothness", p.F( "_Glossiness", 0.5f ) ), 0f, 1f ) );
		// Synty Generic_Standard: keyword-gated map (R metallic, A smoothness). URP Lit: _MetallicGlossMap the same way.
		var msName = p.Keywords.Contains( "_USE_METALLIC_SMOOTHNESS_MAP" ) ? p.FirstTexture( ["_Metallic_Smoothness_Map"] )
			: p.Keywords.Contains( "_METALLICSPECGLOSSMAP" ) ? p.FirstTexture( ["_MetallicGlossMap"] ) : null;
		material.Set( "g_tMetalSmooth", p.T( msName ) ?? Texture.White );
		material.Set( "g_flUseMetalSmoothMap", msName is not null ? 1f : 0f );

		var skin = p.T( "_Skin_Mask" );
		var hair = p.T( "_Hair_Mask" );
		material.Set( "g_tSkinMask", skin ?? Texture.Black );
		material.Set( "g_tHairMask", hair ?? Texture.Black );
		material.Set( "g_vSkinColor", Rgb( Linear( p.C( "_Skin_Color" ) ?? Color.White ) ) );
		material.Set( "g_vHairColor", Rgb( Linear( p.C( "_Hair_Color" ) ?? Color.White ) ) );
		material.Set( "g_flUseCharacterMasks", skin is not null || hair is not null ? 1f : 0f );

		SetBlending( material, p );
	}

	static void SetupUnlit( Material material, Props p )
	{
		var colorName = p.FirstTexture( ColorTextures );
		var raw = p.C( Tints ) ?? Color.White;
		var tint = Linear( raw );
		material.Set( "g_tColor", p.T( colorName ) ?? Texture.White );
		material.Set( "g_vColorTint", new Vector4( tint.r, tint.g, tint.b, raw.a ) );
		material.Set( "g_vTexCoordScaleOffset", p.ST( colorName ) );
		material.Set( "g_tEmission", Texture.White );
		material.Set( "g_vEmissionColor", Vector3.Zero );
		SetBlending( material, p, castShadows: false );
	}

	static void SetupTriplanar( Material material, Props p )
	{
		var tint = Linear( p.C( "_Color_Tint" ) ?? Color.White );
		material.Set( "g_vColorTint", new Vector4( tint.r, tint.g, tint.b, 1f ) );

		material.Set( "g_tColor", p.T( "_Base_Texture" ) ?? Texture.White );
		material.Set( "g_vTexCoordScaleOffset", TilingOffset( p, "_Base_Tiling", "_Base_Offset", 1f ) );
		material.Set( "g_flUseBaseTexture", p.On( "_Enable_Base_Texture" ) && p.T( "_Base_Texture" ) is not null ? 1f : 0f );

		material.Set( "g_tNormal", p.T( "_Normal_Texture" ) ?? FlatNormal );
		material.Set( "g_vNormalScaleOffset", TilingOffset( p, "_Normal_Tiling", "_Normal_Offset", 1f ) );
		material.Set( "g_flUseNormalTexture", p.On( "_Enable_Normal_Texture" ) && p.T( "_Normal_Texture" ) is not null ? 1f : 0f );
		material.Set( "g_flNormalStrength", p.F( "_Normal_Intensity", 1f ) );

		material.Set( "g_flMetallic", Math.Clamp( p.F( "_Metallic", 0f ), 0f, 1f ) );
		material.Set( "g_flSmoothness", Math.Clamp( p.F( "_Smoothness", 0f ), 0f, 1f ) );

		var side = p.T( "_Triplanar_Texture_Side" );
		var top = p.T( "_Triplanar_Texture_Top" ) ?? side;
		var bottom = p.T( "_Triplanar_Texture_Bottom" ) ?? side;
		material.Set( "g_flUseTriplanar", p.On( "_Enable_Triplanar_Texture" ) && side is not null ? 1f : 0f );
		material.Set( "g_tTriSide", side ?? Texture.White );
		material.Set( "g_tTriTop", top ?? Texture.White );
		material.Set( "g_tTriBottom", bottom ?? Texture.White );

		var nSide = p.T( "_Triplanar_Normal_Texture_Side" );
		material.Set( "g_flUseTriplanarNormals", p.On( "_Enable_Triplanar_Normals" ) && nSide is not null ? 1f : 0f );
		material.Set( "g_tTriNormalSide", nSide ?? FlatNormal );
		material.Set( "g_tTriNormalTop", p.T( "_Triplanar_Normal_Texture_Top" ) ?? nSide ?? FlatNormal );
		material.Set( "g_tTriNormalBottom", p.T( "_Triplanar_Normal_Texture_Bottom" ) ?? nSide ?? FlatNormal );
		material.Set( "g_flTriNormalStrength", p.F( "_Normal_Intensity", 1f ) );

		material.Set( "g_flTriIntensity", p.F( "_Triplanar_Intensity", 1f ) );
		// The graph remaps these before use: fade 0..1 -> 0.1..50, top-to-side 0..1 -> 0.25..4.
		material.Set( "g_flTriFade", Remap( Math.Clamp( p.F( "_Triplanar_Fade", 1f ), 0f, 1f ), 0.1f, 50f ) );
		material.Set( "g_flTriTopToSide", Remap( Math.Clamp( p.F( "_Triplanar_Top_To_Side_Difference", 0.2f ), 0f, 1f ), 0.25f, 4f ) );
		// Synty multiplies the triplanar tilings by 0.01 (texture repeats per 100 m at tiling 1).
		foreach ( var (slot, prop) in new[] { ("g_vTriTop", "Top"), ("g_vTriSide", "Side"), ("g_vTriBottom", "Bottom") } )
		{
			material.Set( slot, TilingOffset( p, $"_Triplanar_Tiling_{prop}", $"_Triplanar_Offset_{prop}", 0.01f ) );
			material.Set( slot.Replace( "g_vTri", "g_vTriNormal" ), TilingOffset( p, $"_Triplanar_Normal_Tiling_{prop}", $"_Triplanar_Normal_Offset_{prop}", 0.01f ) );
		}

		SetBlending( material, p, canBlend: false );
	}

	static void SetupFoliage( Material material, Props p )
	{
		material.Set( "g_tLeaf", p.T( "_Leaf_Texture" ) ?? Texture.White );
		material.Set( "g_tTrunk", p.T( "_Trunk_Texture" ) ?? p.T( "_Leaf_Texture" ) ?? Texture.White );
		material.Set( "g_tLeafNormal", p.T( "_Leaf_Normal" ) ?? FlatNormal );
		material.Set( "g_tTrunkNormal", p.T( "_Trunk_Normal" ) ?? FlatNormal );
		material.Set( "g_vLeafST", TilingOffset( p, "_Leaf_Tiling", "_Leaf_Offset", 1f ) );
		material.Set( "g_vTrunkST", TilingOffset( p, "_Trunk_Tiling", "_Trunk_Offset", 1f ) );
		material.Set( "g_vLeafNormalST", TilingOffset( p, "_Leaf_Normal_Tiling", "_Leaf_Normal_Offset", 1f ) );
		material.Set( "g_vTrunkNormalST", TilingOffset( p, "_Trunk_Normal_Tiling", "_Trunk_Normal_Offset", 1f ) );

		Vector3 Col( string n ) => Rgb( Linear( p.C( n ) ?? Color.White ) );
		material.Set( "g_vLeafBaseColor", Col( "_Leaf_Base_Color" ) );
		material.Set( "g_vLeafNoiseColor", Col( "_Leaf_Noise_Color" ) );
		material.Set( "g_vLeafNoiseLargeColor", Col( "_Leaf_Noise_Large_Color" ) );
		material.Set( "g_vTrunkBaseColor", Col( "_Trunk_Base_Color" ) );
		material.Set( "g_vTrunkNoiseColor", Col( "_Trunk_Noise_Color" ) );
		material.Set( "g_flUseColorNoise", p.On( "_Use_Color_Noise", true ) ? 1f : 0f );
		material.Set( "g_flLeafFlatColor", p.On( "_Leaf_Flat_Color" ) ? 1f : 0f );
		material.Set( "g_flTrunkFlatColor", p.On( "_Trunk_Flat_Color_Switch" ) ? 1f : 0f );
		material.Set( "g_flNoiseSmallFreq", p.F( "_Color_Noise_Small_Freq", 0.78f ) );
		material.Set( "g_flNoiseLargeFreq", p.F( "_Color_Noise_Large_Freq", 0.68f ) );

		material.Set( "g_flUseLeafNormal", p.On( "_Enable_Leaf_Normal" ) && p.T( "_Leaf_Normal" ) is not null ? 1f : 0f );
		material.Set( "g_flUseTrunkNormal", p.On( "_Enable_Trunk_Normal" ) && p.T( "_Trunk_Normal" ) is not null ? 1f : 0f );
		material.Set( "g_flLeafNormalStrength", p.F( "_Leaf_Normal_Strength", 0.5f ) );
		material.Set( "g_flTrunkNormalStrength", p.F( "_Trunk_Normal_Strength", 0.5f ) );
		material.Set( "g_flLeafSmoothness", Math.Clamp( p.F( "_Leaf_Smoothness", 0.2f ), 0f, 1f ) );
		material.Set( "g_flTrunkSmoothness", Math.Clamp( p.F( "_Trunk_Smoothness", 0.2f ), 0f, 1f ) );
		material.Set( "g_flLeafMetallic", Math.Clamp( p.F( "_Leaf_Metallic", 0f ), 0f, 1f ) );
		material.Set( "g_flTrunkMetallic", Math.Clamp( p.F( "_Trunk_Metallic", 0f ), 0f, 1f ) );

		// The graph always clips at _Alpha_Clip_Threshold; leaf cards are double-sided unless _Cull says otherwise.
		material.SetFeature( "F_ALPHA_TEST", 1 );
		material.Set( "g_flAlphaTestReference", Math.Clamp( p.F( "_Alpha_Clip_Threshold", 0.5f ), 0.01f, 0.99f ) );
		if ( !p.Floats.TryGetValue( "_Cull", out var cull ) || cull < 0.5f )
			material.SetFeature( "F_RENDER_BACKFACES", 1 );
	}

	static float Remap( float t, float min, float max ) => min + (max - min) * t;

	/// <summary>A Synty Vector2 tiling/offset pair (stored in m_Colors), as (scale * multiplier, offset).</summary>
	static Vector4 TilingOffset( Props p, string tiling, string offset, float multiplier )
	{
		var t = p.C( tiling ) ?? new Color( 1, 1, 0, 0 );
		var o = p.C( offset ) ?? new Color( 0, 0, 0, 0 );
		return new Vector4( t.r * multiplier, t.g * multiplier, o.r, o.g );
	}

	/// <summary>The old stock-shader approximation, used when our shaders aren't deployed.</summary>
	static Material CreateComplex( string name, Props p )
	{
		var colorName = p.Kind switch
		{
			Kind.Foliage => p.FirstTexture( ["_Leaf_Texture", "_Trunk_Texture"] ),
			Kind.Triplanar => p.FirstTexture( ["_Base_Texture", "_Triplanar_Texture_Side"] ),
			_ => p.FirstTexture( ColorTextures ),
		};
		var normalName = p.FirstTexture( NormalTextures );
		var tint = p.C( Tints ) ?? Color.White;

		var material = Material.Create( name, "shaders/complex.shader" );
		material.Set( "g_tColor", p.T( colorName ) ?? Texture.White );
		// A runtime complex.shader material leaves every other texture slot on the engine's 2x2 checker, which showed
		// as a black/white checker in ambient light (AO slot). Bind neutral textures to every slot we don't map.
		// complex.shader reads RGB normals, so DXT5nm (format 12, X in alpha) maps get the flat normal instead.
		var normal = normalName is not null && p.Formats.GetValueOrDefault( normalName ) != 12 ? p.T( normalName ) : null;
		material.Set( "g_tNormal", normal ?? FlatNormal );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		material.Set( "g_tMetalness", Texture.White ); // scaled by g_flMetalness
		material.Set( "g_tTintMask", Texture.White );
		material.Set( "g_tSelfIllumMask", Texture.Black );
		material.Set( "g_vColorTint", tint.WithAlpha( 1f ) );
		var st = p.ST( colorName );
		material.Set( "g_vTexCoordScale", new Vector2( st.x, st.y ) );
		material.Set( "g_vTexCoordOffset", new Vector2( st.z, st.w ) );
		if ( p.Translucent )
		{
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.SetFeature( "F_DO_NOT_CAST_SHADOWS", 1 );
			material.Set( "g_flOpacityScale", tint.a );
		}
		else if ( p.AlphaTest )
		{
			material.SetFeature( "F_ALPHA_TEST", 1 );
			material.Set( "g_flAlphaTestReference", p.Cutoff );
		}
		material.Set( "g_flRoughnessScaleFactor", Math.Clamp( 1f - p.F( "_Smoothness", p.F( "_Glossiness", 0.3f ) ), 0f, 1f ) );
		material.Set( "g_flMetalness", Math.Clamp( p.F( "_Metallic", 0f ), 0f, 1f ) );
		return material;
	}

	static Kind Classify( string shader )
	{
		if ( shader == "Synty/Foliage" ) return Kind.Foliage;
		if ( shader == "Synty/PolygonShader" ) return Kind.Triplanar;
		if ( shader.Contains( "Unlit", StringComparison.OrdinalIgnoreCase ) || shader.StartsWith( "Legacy Shaders/Particles", StringComparison.Ordinal ) )
			return Kind.Unlit;
		return Kind.Lit;
	}

	/// <summary>Texture properties each kind reads; only these are decoded (AllIn1-style materials reference a dozen helpers).</summary>
	static IEnumerable<string> WantedTextures( Kind kind ) => kind switch
	{
		Kind.Foliage => ["_Leaf_Texture", "_Trunk_Texture", "_Leaf_Normal", "_Trunk_Normal"],
		Kind.Triplanar => ["_Base_Texture", "_Normal_Texture", "_Triplanar_Texture_Top", "_Triplanar_Texture_Side", "_Triplanar_Texture_Bottom",
			"_Triplanar_Normal_Texture_Top", "_Triplanar_Normal_Texture_Side", "_Triplanar_Normal_Texture_Bottom"],
		Kind.Unlit => ColorTextures,
		_ => ColorTextures.Concat( NormalTextures ).Concat( EmissionTextures ).Concat( ["_Metallic_Smoothness_Map", "_MetallicGlossMap", "_Skin_Mask", "_Hair_Mask"] ),
	};

	static Props? ReadProps( UnityGameMount host, AssetPPtr ptr )
	{
		var inst = host.Assets.Files.FirstOrDefault( f => string.Equals( f.name, ptr.FilePath, StringComparison.OrdinalIgnoreCase ) );
		if ( inst is null || ptr.PathId == 0 ) return null;

		var mat = host.Assets.GetBaseField( inst, ptr.PathId );
		var saved = mat["m_SavedProperties"];
		var shaderName = ShaderName( host, inst, mat );

		var p = new Props { Name = mat["m_Name"].AsString, Shader = shaderName, Kind = Classify( shaderName ) };
		p.Queue = mat["m_CustomRenderQueue"].IsDummy ? -1 : mat["m_CustomRenderQueue"].AsInt;

		foreach ( var list in new[] { "m_ValidKeywords.Array", "m_InvalidKeywords.Array" } )
			if ( !mat[list].IsDummy )
				foreach ( var k in mat[list].Children ) p.Keywords.Add( k.AsString );
		if ( !mat["m_ShaderKeywords"].IsDummy ) // pre-2021 materials
			foreach ( var k in (mat["m_ShaderKeywords"].AsString ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries ) ) p.Keywords.Add( k );

		foreach ( var pair in saved["m_Colors.Array"].Children )
		{
			var c = pair["second"];
			p.Colors[pair["first"].AsString] = new Color( c["r"].AsFloat, c["g"].AsFloat, c["b"].AsFloat, c["a"].AsFloat );
		}
		foreach ( var pair in saved["m_Floats.Array"].Children )
			p.Floats[pair["first"].AsString] = pair["second"].AsFloat;

		var wanted = new HashSet<string>( WantedTextures( p.Kind ), StringComparer.Ordinal );
		foreach ( var pair in saved["m_TexEnvs.Array"].Children )
		{
			var propName = pair["first"].AsString;
			var env = pair["second"];
			var scale = env["m_Scale"].IsDummy ? Vector2.One : new Vector2( env["m_Scale"]["x"].AsFloat, env["m_Scale"]["y"].AsFloat );
			var offset = env["m_Offset"].IsDummy ? Vector2.Zero : new Vector2( env["m_Offset"]["x"].AsFloat, env["m_Offset"]["y"].AsFloat );
			if ( scale.x == 0 || scale.y == 0 ) scale = Vector2.One; // a zero scale would collapse the texture to one texel
			p.Tiling[propName] = (scale, offset);

			if ( !wanted.Contains( propName ) ) continue;
			if ( DecodeTexture( host, inst, AssetPPtr.FromField( env["m_Texture"] ), out var format ) is { } texture )
			{
				p.Textures[propName] = texture;
				p.Formats[propName] = format;
			}
		}
		return p;
	}

	static string ShaderName( UnityGameMount host, AssetsFileInstance inst, AssetTypeValueField mat )
	{
		try
		{
			var sh = host.Assets.GetExtAsset( inst, mat["m_Shader"] );
			if ( sh.baseField is null ) return "";
			var parsed = sh.baseField["m_ParsedForm"];
			return !parsed.IsDummy ? parsed["m_Name"].AsString : sh.baseField["m_Name"].AsString;
		}
		catch ( Exception )
		{
			return "";
		}
	}

	static Texture? DecodeTexture( UnityGameMount host, AssetsFileInstance from, AssetPPtr p, out int format )
	{
		format = -1;
		if ( p.PathId == 0 ) return null;
		var file = host.Resolve( from, p.FileId );
		if ( file is null ) return null;
		var info = file.file.GetAssetInfo( p.PathId );
		if ( info is null || info.TypeId != (int)AssetClassID.Texture2D ) return null;
		var texture = host.GetTexture( file, p.PathId );
		if ( texture is not null )
			format = host.TextureFormats.GetValueOrDefault( (file.name.ToLowerInvariant(), p.PathId), -1 );
		return texture;
	}
}
