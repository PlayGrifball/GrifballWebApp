/**
 * What the game draws round the ball so that one finds it: a pale blue rim, and a ring that lies level round its middle.
 *
 * The game has an outline for a game's objective by who has it (globals\outlines\objective_neutral, _friendly and _hostile;
 * EXACT that they are, their colors are the player's own HUD settings). The ring's source was not found: the map's ball and
 * its stand have no such effect.
 *
 * MEASURED on the game's own pictures (Sigma Stadium, shots 5, 9, 10, 11, 16 and 19, the ball on its stand 34 to 81 m away): the
 * rim is two pixels of 1080 wide at every distance, the ring one and a half, 0.79 m from the ball's middle and as high as
 * that; where the ball and its rim are before or behind it, only they are seen; the ring is faint where it is seen nearly from the side (shots 9 and 11).
 * INFERRED: the ring is there wherever the ball lies free, and none where it is carried; a carried ball's rim has the
 * color of its carrier's team, as the names of the game's outlines say.
 */
type Three = typeof import('three');
type Object3D = InstanceType<Three['Object3D']>;

/** The ball's radius, and the ring's, in meters. */
const BALL_RADIUS = 0.15;
export const RING_RADIUS = 0.79;
/** How wide they are on the screen, as a share of its height. */
const RIM_WIDTH = 2 / 1080, RING_WIDTH = 1.5 / 1080;
/** Their colors in the game's pictures (sRGB). */
export const FREE_RIM = '#a0d7eb';
export const FREE_RING = '#b9dcf4';
/** MEASURED: what the game's display leaves of a color this bright, beside the exposure (its grade and its curve). */
export const DISPLAY_KEEPS = 0.65;
const TURNS = 96;

const VARYINGS = 'varying vec2 vAt;\nuniform vec3 color;\nuniform float exposure;\n';
/** GLSL: how many meters a share of the screen's height is, this far from the eye. */
const perScreen = (width: number) => /* glsl */ `float across( float away ) { return ${width.toExponential(6)} * 2.0 * away / projectionMatrix[ 1 ][ 1 ]; }`;

/** A square that faces the eye, as wide as the ball and its rim, in front of what the ball stands in. */
const RIM_VERTEX = /* glsl */ `${VARYINGS}${perScreen(RIM_WIDTH)}
varying float vWide;
void main() {
	vec4 middle = modelViewMatrix * vec4( 0.0, 0.0, 0.0, 1.0 );
	vWide = across( - middle.z );
	vAt = position.xy * ( ${BALL_RADIUS.toFixed(3)} + 2.0 * vWide );
	gl_Position = projectionMatrix * ( middle + vec4( vAt, 0.0, 0.0 ) );
	vec4 nearer = projectionMatrix * ( middle + vec4( 0.0, 0.0, ${BALL_RADIUS.toFixed(3)}, 0.0 ) );
	gl_Position.z = nearer.z / nearer.w * gl_Position.w;
}`;
const RIM_FRAGMENT = /* glsl */ `${VARYINGS}varying float vWide;
void main() {
	float off = ( length( vAt ) - ${BALL_RADIUS.toFixed(3)} ) / vWide;
	float shown = smoothstep( - 0.25, 0.25, off ) * ( 1.0 - smoothstep( 0.75, 1.25, off ) );
	if ( shown <= 0.0 ) discard;
	gl_FragColor = vec4( color / exposure, shown );
	#include <colorspace_fragment>
}`;
/** A band round the ball, level, each of its places moved out or in by half its width as the screen has it. */
const RING_VERTEX = /* glsl */ `${VARYINGS}${perScreen(RING_WIDTH)}
varying vec3 vHere;
varying vec3 vMiddle;
varying float vShown;
void main() {
	vec4 here = modelViewMatrix * vec4( position.x, 0.0, position.y, 1.0 );
	vec4 next = modelViewMatrix * vec4( position.x - 0.01 * position.y, 0.0, position.y + 0.01 * position.x, 1.0 );
	vec2 along = next.xy / next.z - here.xy / here.z;
	vec2 aside = normalize( vec2( - along.y, along.x ) + vec2( 0.0, 1e-9 ) );
	here.xy += aside * position.z * across( - here.z );
	vAt = vec2( position.z, 0.0 );
	vHere = here.xyz;
	vMiddle = ( modelViewMatrix * vec4( 0.0, 0.0, 0.0, 1.0 ) ).xyz;
	// Fainter the flatter it is seen
	vShown = clamp( 6.0 * abs( dot( normalize( vMiddle ), normalize( ( modelViewMatrix * vec4( 0.0, 1.0, 0.0, 0.0 ) ).xyz ) ) ), 0.25, 1.0 );
	gl_Position = projectionMatrix * here;
}`;
const RING_FRAGMENT = /* glsl */ `${VARYINGS}varying vec3 vHere;
varying vec3 vMiddle;
varying float vShown;
void main() {
	// Not over the ball
	if ( length( vHere.xy / vHere.z - vMiddle.xy / vMiddle.z ) * abs( vMiddle.z ) < ${BALL_RADIUS.toFixed(3)} ) discard;
	gl_FragColor = vec4( color / exposure, vShown * ( 1.0 - smoothstep( 0.35, 0.65, abs( vAt.x ) ) ) );
	#include <colorspace_fragment>
}`;

/** The ball's marks, to hang on it. `exposed` is what the game's display makes of a color (none: nothing): they are drawn so that it leaves them theirs. */
export function ballMarks(THREE: Three, exposed: () => number = () => 1) {
  const group = new THREE.Group();
  group.name = 'ball-marks';
  const exposure = { value: 1 };
  const drawn = (vertexShader: string, fragmentShader: string, color: string) => new THREE.ShaderMaterial({
    vertexShader, fragmentShader, uniforms: { color: { value: new THREE.Color(color) }, exposure }, transparent: true, depthWrite: false, side: THREE.DoubleSide,
  });
  const rim = new THREE.Mesh(new THREE.PlaneGeometry(2, 2), drawn(RIM_VERTEX, RIM_FRAGMENT, FREE_RIM));
  rim.name = 'ball-rim';
  const band: number[] = [], corners: number[] = [];
  for (let i = 0; i < TURNS; i++) {
    const turn = i / TURNS * Math.PI * 2, at = i * 2, next = (i + 1) % TURNS * 2;
    for (const side of [-1, 1]) band.push(Math.cos(turn) * RING_RADIUS, Math.sin(turn) * RING_RADIUS, side);
    corners.push(at, at + 1, next, next, at + 1, next + 1);
  }
  const shape = new THREE.BufferGeometry();
  shape.setAttribute('position', new THREE.Float32BufferAttribute(band, 3));
  shape.setIndex(corners);
  const ring = new THREE.Mesh(shape, drawn(RING_VERTEX, RING_FRAGMENT, FREE_RING));
  ring.name = 'ball-ring';
  for (const mark of [rim, ring]) {
    // Their corners are placed by the shader
    mark.frustumCulled = false;
    mark.raycast = () => undefined;
    mark.onBeforeRender = () => { exposure.value = exposed(); };
    group.add(mark);
  }
  return {
    group: group as Object3D,
    /** Shows the ball as lying free, or as carried by one of this team's color. */
    show(carrier: string | null) {
      ring.visible = carrier === null;
      (rim.material.uniforms['color'].value as InstanceType<Three['Color']>).set(carrier ?? FREE_RIM);
    },
    dispose() {
      for (const mark of [rim, ring]) {
        mark.geometry.dispose();
        mark.material.dispose();
      }
    },
  };
}
