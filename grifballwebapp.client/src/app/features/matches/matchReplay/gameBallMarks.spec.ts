import * as THREE from 'three';
import { ballMarks, FREE_RIM, RING_RADIUS } from './gameBallMarks';

type Mark = InstanceType<typeof THREE.Mesh<THREE.BufferGeometry<THREE.NormalBufferAttributes>, THREE.ShaderMaterial>>;
const parts = (marks: ReturnType<typeof ballMarks>) => ['ball-rim', 'ball-ring'].map(name => marks.group.getObjectByName(name) as Mark);
const colorOf = (mark: Mark) => `#${(mark.material.uniforms['color'].value as InstanceType<typeof THREE.Color>).getHexString()}`;

describe('ballMarks', () => {
  it('shows a free ball with its rim and its ring', () => {
    const marks = ballMarks(THREE), [rim, ring] = parts(marks);
    marks.show(null);
    expect(rim.visible).toBeTrue();
    expect(ring.visible).toBeTrue();
    expect(colorOf(rim)).toBe(FREE_RIM);
  });

  it('gives a carried ball its carrier\'s color and no ring, and a dropped one its own again', () => {
    const marks = ballMarks(THREE), [rim, ring] = parts(marks);
    marks.show('#ff3020');
    expect(ring.visible).toBeFalse();
    expect(colorOf(rim)).toBe('#ff3020');
    marks.show(null);
    expect(ring.visible).toBeTrue();
    expect(colorOf(rim)).toBe(FREE_RIM);
  });

  it('lays the ring round the ball at one distance, closed', () => {
    const [, ring] = parts(ballMarks(THREE));
    const at = ring.geometry.getAttribute('position'), corners = [...ring.geometry.getIndex()!.array];
    for (let i = 0; i < at.count; i++) expect(Math.hypot(at.getX(i), at.getY(i))).toBeCloseTo(RING_RADIUS, 5);
    expect(Math.max(...corners)).toBe(at.count - 1);
    expect(corners.slice(-6)).toContain(0);
  });

  it('is drawn against the exposure of the moment, so that the display leaves its color', () => {
    let exposed = 1;
    const [rim, ring] = parts(ballMarks(THREE, () => exposed));
    exposed = 0.25;
    for (const mark of [rim, ring]) {
      (mark.onBeforeRender as () => void)();
      expect(mark.material.uniforms['exposure'].value).toBe(0.25);
    }
  });

  it('is never picked, and gives back what it holds', () => {
    const marks = ballMarks(THREE);
    const hits = new THREE.Raycaster(new THREE.Vector3(0, 0, 5), new THREE.Vector3(0, 0, -1)).intersectObject(marks.group, true);
    expect(hits).toEqual([]);
    const gone = parts(marks).flatMap(mark => [spyOn(mark.geometry, 'dispose'), spyOn(mark.material, 'dispose')]);
    marks.dispose();
    for (const one of gone) expect(one).toHaveBeenCalledTimes(1);
  });
});
