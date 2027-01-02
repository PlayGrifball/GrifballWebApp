/**
 * How Halo Infinite makes a Forge Reflection Volume's cubemap for the rougher surfaces: its own filter, for the cubemap
 * the court is drawn into (gameReflectionVolume.ts).
 *
 * EXACT (Forge's cubemap capture, 0x142a558b8 -> 0x1428ee7e8 -> 0x1428ed068, and its compute shaders, exsh 89):
 * - the court is drawn into faces of 128 pixels, whose smaller levels are plain averages of four (shader entry 2, called
 *   for a capture without its limit on bright texels);
 * - the cubemap has levels while a face has 4 pixels or more: 128, 64, 32, 16, 8, 4. Level i is blurred for roughness
 *   i / 5 (entry 0, the shader below): GGX with a = roughness^2, 32 directions (Hammersley's), each read at the level
 *   whose texels cover 1 / 32 of the lobe, worked out as if the faces had 512 pixels (so two levels blurrier than the
 *   faces need), and weighted by the cosine over (1 + the color's luminance). That last weight is what keeps a small
 *   bright thing (the glare round the sun) from standing out of the blur as a spot;
 * - a surface reads level 10 x its roughness (at least 0.05), the last level past it (the reflection pass, shbc
 *   -1074107663). So a surface of roughness 0.22 reads what was blurred for 0.44.
 * - the cubemap holds the light as it is: a capture is drawn at an exposure of 1 (0x1422e50a9), not the camera's, so the
 *   luminance in the weight is the light's own.
 * INFERRED: a direction reads one level of the drawn faces, not a mix of two (the sampler's name, BilinearWrap).
 */
type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;
type Texture = InstanceType<Three['Texture']>;
type WebGLRenderer = InstanceType<Three['WebGLRenderer']>;

/** Exact: a face's pixels at the first level. */
export const CUBE_SIZE = 128;
/** Exact: how many levels have faces of 4 pixels or more. */
export const CUBE_LEVELS = 6;
/** Exact: the directions a texel's blur takes. */
export const CUBE_SAMPLES = 32;
/** Exact: the texels' solid angle the level of a direction is worked out from is that of faces of this many pixels (15645.5675 = 6 x 512^2 / (32 pi)). */
export const CUBE_SOLID_ANGLE = 15645.5675;

/** The roughness a level of the cubemap is blurred for. */
export const levelRoughness = (level: number) => level / (CUBE_LEVELS - 1);

/** GLSL: the level a surface of this `roughness` reads. */
export const CUBE_LEVEL_GLSL = 'max( 10.0 * min( roughness, 0.99 ), 0.05 )';

export const CUBE_FILTER_FRAGMENT = /* glsl */ `
varying vec3 vWorldDirection;
uniform samplerCube source;
uniform float roughness;
void main() {
	vec3 n = normalize( vWorldDirection );
	if ( roughness == 0.0 ) {
		gl_FragColor = vec4( textureLod( source, n, 0.0 ).rgb, 1.0 );
		return;
	}
	float a2 = roughness * roughness * roughness * roughness;
	vec3 up = abs( n.y ) < 0.99999 ? vec3( 0.0, 1.0, 0.0 ) : vec3( 1.0, 0.0, 0.0 );
	vec3 tangent = normalize( cross( up, n ) ), across = cross( n, tangent );
	vec3 sum = vec3( 0.0 );
	float weights = 0.0;
	for ( uint i = 0u; i < ${CUBE_SAMPLES}u; i ++ ) {
		// The van der Corput sequence of five bits: i's bits the other way round
		uint bits = ( ( i & 1u ) << 4u ) | ( ( i & 2u ) << 2u ) | ( i & 4u ) | ( ( i & 8u ) >> 2u ) | ( ( i & 16u ) >> 4u );
		float turn = float( i ) * 6.28318530718 / ${CUBE_SAMPLES}.0, along = float( bits ) / ${CUBE_SAMPLES}.0;
		float nh = sqrt( ( 1.0 - along ) / ( 1.0 + ( a2 - 1.0 ) * along ) ), sine = sqrt( 1.0 - nh * nh );
		vec3 h = tangent * cos( turn ) * sine + across * sin( turn ) * sine + n * nh;
		vec3 l = 2.0 * dot( n, h ) * h - n;
		float nl = min( dot( n, l ), 1.0 );
		if ( nl > 0.0 ) {
			float k = nh * nh * ( a2 - 1.0 ) + 1.0;
			float density = a2 / ( k * k ) * nh / ( 4.0 * clamp( dot( l, h ), 0.0, 1.0 ) );
			float level = clamp( 0.5 * log2( ${CUBE_SOLID_ANGLE} / density ), 0.0, ${CUBE_LEVELS}.0 );
			vec3 light = textureLod( source, l, floor( level + 0.5 ) ).rgb;
			float weight = nl / ( 1.0 + dot( vec3( 0.2125, 0.7154, 0.0721 ), light ) );
			sum += light * weight;
			weights += weight;
		}
	}
	gl_FragColor = vec4( weights > 0.0 ? sum / weights : sum, 1.0 );
}`;

/** Where the cubemap is drawn from (the scene's axes), and how near and far it sees. */
export interface CubeView {
  readonly position: readonly [number, number, number];
  readonly near: number;
  readonly far: number;
  /** What is drawn before each face, for it (a pass over what its camera sees, into a picture of its own): the camera, and the pixels a side. */
  readonly beforeFace?: (camera: InstanceType<Three['PerspectiveCamera']>, side: number) => void;
}

/** One of the six faces of the scene, as three.js's own CubeCamera draws them, with `beforeFace` before it. */
function drawFace(renderer: WebGLRenderer, court: InstanceType<Three['CubeCamera']>, scene: Object3D, face: number, beforeFace?: CubeView['beforeFace']) {
  // The court's camera is always made with WebGL's target, not the node renderer's
  const renderTarget = court.renderTarget as InstanceType<Three['WebGLCubeRenderTarget']>, before = renderer.getRenderTarget(), automatic = renderTarget.texture.mipmapsAutoUpdate, camera = court.children[face] as InstanceType<Three['PerspectiveCamera']>;
  if (court.coordinateSystem !== renderer.coordinateSystem) {
    court.coordinateSystem = renderer.coordinateSystem;
    court.updateCoordinateSystem();
  }
  court.updateMatrixWorld();
  try {
    beforeFace?.(camera, renderTarget.width);
    // Its levels are made with the last face, when all six are there
    renderTarget.texture.mipmapsAutoUpdate = automatic && face === 5;
    renderer.setRenderTarget(renderTarget, face);
    renderer.render(scene, camera);
  } finally {
    renderTarget.texture.mipmapsAutoUpdate = automatic;
    renderer.setRenderTarget(before);
  }
}

/** What a cubemap's levels are blurred with: a box round the camera, in the filter's shader. One serves any number of cubemaps, and may have its shader made before the first. */
export function cubeFilter(THREE: Three) {
  const material = new THREE.ShaderMaterial({
    name: 'game-cube-filter', side: THREE.BackSide, blending: THREE.NoBlending, depthTest: false, depthWrite: false,
    uniforms: { source: { value: null as Texture | null }, roughness: { value: 0 } },
    vertexShader: THREE.ShaderChunk.cube_vert, fragmentShader: CUBE_FILTER_FRAGMENT,
  });
  const box = new THREE.Mesh(new THREE.BoxGeometry(5, 5, 5), material);
  return { box, uniforms: material.uniforms, dispose: () => { box.geometry.dispose(); material.dispose(); } };
}

/** A cubemap drawn a step at a time: `step` draws the next of it, and says whether there is more to draw. Its picture is whole after the last. */
export interface CubeInSteps { readonly texture: Texture, step(): boolean, dispose(): void }

/**
 * `scene` drawn from the view's place into a cubemap whose levels are the game's, by `filter` (one of its own without):
 * a face a step, then the levels. All of it at once held the page for half a second. Release with dispose.
 */
export function filteredCubeInSteps(THREE: Three, renderer: WebGLRenderer, scene: Object3D, view: CubeView, filter?: ReturnType<typeof cubeFilter>): CubeInSteps {
  const target = (levels: boolean) => new THREE.WebGLCubeRenderTarget(CUBE_SIZE, {
    minFilter: THREE.LinearMipmapLinearFilter, magFilter: THREE.LinearFilter, type: THREE.HalfFloatType, colorSpace: THREE.LinearSRGBColorSpace,
    generateMipmaps: levels, depthBuffer: levels,
  });
  const drawn = target(true), made = target(false);
  for (let level = 0; level < CUBE_LEVELS; level++) made.texture.mipmaps.push({ width: CUBE_SIZE >> level, height: CUBE_SIZE >> level } as never);
  const own = filter ? null : cubeFilter(THREE), { box, uniforms } = (filter ?? own)!;
  const court = new THREE.CubeCamera(view.near, view.far, drawn);
  court.position.set(...view.position);
  let face = 0;
  /** What only the drawing of it takes. */
  const letGo = () => {
    drawn.dispose();
    own?.dispose();
  };
  const blur = () => {
    const levels = new THREE.CubeCamera(1, 10, made);
    uniforms['source'].value = drawn.texture;
    try {
      for (let level = 0; level < CUBE_LEVELS; level++) {
        uniforms['roughness'].value = levelRoughness(level);
        levels.activeMipmapLevel = level;
        // The renderer takes the target's viewport as it is, whatever the level
        made.viewport.set(0, 0, CUBE_SIZE >> level, CUBE_SIZE >> level);
        levels.update(renderer, box as never);
      }
      made.viewport.set(0, 0, CUBE_SIZE, CUBE_SIZE);
    } finally {
      uniforms['source'].value = null;
    }
  };
  return {
    texture: made.texture,
    step() {
      if (face > 6) return false;
      const cleared = renderer.autoClear;
      try {
        renderer.autoClear = true;
        if (face < 6) drawFace(renderer, court, scene, face, view.beforeFace);
        else blur();
      } catch (error) {
        letGo();
        made.dispose();
        face = 7;
        throw error;
      } finally {
        renderer.autoClear = cleared;
      }
      if (++face > 6) letGo();
      return face <= 6;
    },
    dispose() {
      if (face <= 6) letGo();
      face = 7;
      made.dispose();
    },
  };
}

/** The same, all of it now. */
export function gameFilteredCube(THREE: Three, renderer: WebGLRenderer, scene: Object3D, view: CubeView, filter?: ReturnType<typeof cubeFilter>): { texture: Texture, dispose(): void } {
  const { texture, step, dispose } = filteredCubeInSteps(THREE, renderer, scene, view, filter);
  while (step()) { /* To the last */ }
  return { texture, dispose };
}
