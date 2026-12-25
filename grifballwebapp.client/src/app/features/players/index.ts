export { TeamSpartansComponent } from './teamSpartans/teamSpartans.component';
// A rendered Spartan's model in a three.js scene: what another feature's scene (a match's 3D replay) needs to show one
export { applyEnergySwords, ENERGY_SWORD_EXTENSION } from './profile/spartanViewer/energySword';
export type { BladeView } from './profile/spartanViewer/energySword';
export { applyInfiniteCoatings, arraySide, COATING_ROAD, coatingArmor, INFINITE_COATING_EXTENSION, patchCoatingShader, pictureArray, wearsShared } from './profile/spartanViewer/infiniteCoating';
export { coatedCrowd, coatedKind, joinCoatedParts, onePixel } from './profile/spartanViewer/coatedParts';
export { sharedPictures } from './profile/spartanViewer/sharedPictures';
export { sharedTextures } from './profile/spartanViewer/sharedTextures';
export { applyHardLights, exposeLightBeams, HARD_LIGHT_EXTENSION, hardLightSort } from './profile/spartanViewer/hardLight';
export { boundsOf, releaseDecodedPictures, sharpenTextures, shrinkTextures, textureMegabytes, PHONE_WIDTH, onPhone, phoneCopy } from './profile/spartanViewer/spartanModel';
export { keepInView, releaseModel } from './profile/spartanViewer/spartanScene';
export { webglGraphics } from './profile/spartanViewer/sceneGraphics';
export type { SceneGraphics, SceneGraphicsFactory, SceneRenderer } from './profile/spartanViewer/sceneGraphics';
