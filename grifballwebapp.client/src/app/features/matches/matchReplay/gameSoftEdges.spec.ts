import * as THREE from 'three';
import { behindUniforms, lookBehind, SOFT_EDGE_GLSL } from './gameSoftEdges';

describe('gameSoftEdges', () => {
  const camera = new THREE.PerspectiveCamera(50, 2, 0.2, 1000);

  it('gives the effects the solid pieces\' depth, the size of its pixels and the view it was drawn in', () => {
    const behind = behindUniforms(THREE), depth = new THREE.DepthTexture(800, 400);

    lookBehind(behind, depth, 800, 400, camera);

    expect(behind.gameBehind.value).toBe(depth);
    expect(behind.gameBehindTexel.value.toArray()).toEqual([1 / 800, 1 / 400]);
    expect(behind.gameBehindInverse.value.equals(camera.projectionMatrixInverse)).toBeTrue();
    expect(behind.gameBehindSeen.value).toBe(1);
  });

  it('leaves hard edges in a frame that has no depth picture', () => {
    const behind = behindUniforms(THREE);
    lookBehind(behind, new THREE.DepthTexture(8, 8), 8, 8, camera);

    lookBehind(behind, null, 0, 0, camera);

    expect([behind.gameBehind.value, behind.gameBehindSeen.value]).toEqual([null, 0]);
    expect(SOFT_EDGE_GLSL).toContain('if (gameBehindSeen < 0.5 || softRange <= 0.0) return 1.0;');
  });
});
