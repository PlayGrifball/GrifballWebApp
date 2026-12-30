import * as THREE from 'three';
import { helmetCameras, wearCamera } from './replayHelmet';
import { placeOf, skeleton } from './replaySkeleton.testing';

describe('replayHelmet', () => {
  /** The skeleton with a mesh on it: a helmet's corners (on the head) and one of the hips'. */
  const withHelmet = () => {
    const model = skeleton();
    model.updateMatrixWorld(true);
    const [head, hips] = ['b_head', 'b_pelvis'].map(name => model.getObjectByName(name) as THREE.Bone);
    const { x, y, z } = placeOf(model, 'b_head');
    const corners = [[x - 0.2, y, z], [x + 0.2, y + 0.4, z], [x + 5, y, z]];
    const geometry = new THREE.BufferGeometry();
    geometry.setAttribute('position', new THREE.Float32BufferAttribute(corners.flat(), 3));
    geometry.setAttribute('skinIndex', new THREE.Uint16BufferAttribute([0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0], 4));
    geometry.setAttribute('skinWeight', new THREE.Float32BufferAttribute([1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0], 4));
    const mesh = new THREE.SkinnedMesh(geometry);
    model.add(mesh);
    mesh.bind(new THREE.Skeleton([head, hips]), new THREE.Matrix4());
    return { model, head, at: new THREE.Vector3(x, y, z) };
  };
  const near = (v: THREE.Vector3, to: readonly number[]) => v.toArray().forEach((n, i) => expect(n).toBeCloseTo(to[i], 4));

  it('stands in the visor and behind the helmet, looking ahead', () => {
    const { model, at } = withHelmet(), camera = new THREE.PerspectiveCamera(), cameras = helmetCameras(THREE, model)!;

    wearCamera(THREE, camera, cameras, 'visor');
    near(camera.position, [at.x + 0.215, at.y + 0.18, at.z]);
    near(camera.getWorldDirection(new THREE.Vector3()), [1, 0, 0]);
    expect(camera.scale.toArray()).toEqual([1, 1, 1]);

    wearCamera(THREE, camera, cameras, 'helmet');
    near(camera.position, [at.x - 0.62, at.y + 0.5, at.z]);
    near(camera.getWorldDirection(new THREE.Vector3()), new THREE.Vector3(1, -0.12, 0).normalize().toArray());
  });

  it('goes where the head goes, and turns as it turns', () => {
    const { model, at } = withHelmet(), camera = new THREE.PerspectiveCamera(), cameras = helmetCameras(THREE, model)!;
    model.position.set(3, 0, 0);
    model.rotation.y = Math.PI / 2;
    wearCamera(THREE, camera, cameras, 'visor');

    near(camera.position, [3 + at.z, at.y + 0.18, -at.x - 0.215]);
    near(camera.getWorldDirection(new THREE.Vector3()), [0, 0, -1]);
  });

  it('takes a helmet\'s usual size where no mesh tells, and has none for a model without a head', () => {
    const model = skeleton(), camera = new THREE.PerspectiveCamera();
    model.updateMatrixWorld(true);
    wearCamera(THREE, camera, helmetCameras(THREE, model)!, 'visor');
    near(camera.position, placeOf(model, 'b_head').add(new THREE.Vector3(0.165, 0.135, 0)).toArray());
    expect(helmetCameras(THREE, new THREE.Group())).toBeNull();
  });
});
