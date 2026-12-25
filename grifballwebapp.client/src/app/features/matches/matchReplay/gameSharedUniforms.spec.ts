import * as THREE from 'three';
import { leaveOut, sendOnce } from './gameSharedUniforms';

type Uniforms = Record<string, { value: unknown }>;

describe('sendOnce', () => {
  /** A renderer with shaders that read these names, and what each was sent. */
  const drawing = (...read: string[][]) => {
    let sent: string[] = [], inUse: object | null = null;
    const programs = read.map((names, index) => {
      const program = {}, setter = (name: string) => ({ setValue: (gl: unknown, value: unknown) => {
        expect([gl, inUse]).withContext('sent to the shader in use').toEqual(['the context', program]);
        sent.push(`${index} ${name} ${JSON.stringify((value as { toArray?(): number[] }).toArray?.() ?? value)}`);
      } });
      return { program, getUniforms: () => ({ map: Object.fromEntries(names.map(name => [name, setter(name)])) }) };
    });
    const renderer = {
      state: { useProgram: (next: object) => { const other = next !== inUse; inUse = next; return other; } },
      info: { programs }, getContext: () => 'the context',
      render: (...shaders: number[]) => shaders.map(index => renderer.state.useProgram(programs[index].program)),
    };
    return { renderer, frame: (...shaders: number[]) => { sent = []; renderer.render(...shaders); return sent; } };
  };

  it('sends a shader what it reads of them when it comes into use, and no more while nothing changes', () => {
    const { renderer, frame } = drawing(['fog', 'on', 'color'], ['on']), once = sendOnce(renderer);
    once.share({ fog: { value: new THREE.Vector4(1, 2, 3, 4) }, on: { value: 1 } });

    expect(frame(0, 0, 1)).toEqual(['0 fog [1,2,3,4]', '0 on 1', '1 on 1']);
    expect(frame(0, 1)).toEqual([]);
  });

  it('looks at the values once a drawing, and not at all for one whose shaders read none', () => {
    const { renderer, frame } = drawing(['on'], ['picture'], ['on']), once = sendOnce(renderer);
    let looks = 0;
    once.share({ on: { get value() { looks++; return 1; } } });
    frame(0, 1, 2);
    looks = 0;
    frame(1, 1);
    expect(looks).toBe(0);
    frame(0, 2, 0);
    expect(looks).toBe(1);
  });

  it('sends a value again to every shader once it has changed, a place in an array too', () => {
    const names = ['fog', 'sky', 'on', 'tint', 'turn'], { renderer, frame } = drawing(names, names), once = sendOnce(renderer);
    const sky = [new THREE.Vector2(), new THREE.Vector2(1)], fog: Uniforms = { fog: { value: new THREE.Vector3() }, sky: { value: sky }, on: { value: true }, tint: { value: new THREE.Color(0) }, turn: { value: new THREE.Matrix3() } };
    once.share(fog);
    expect(frame(0, 1)).toHaveSize(10);

    sky[1].y = 5;
    expect(frame(0)).toEqual(['0 sky [{"x":0,"y":0},{"x":1,"y":5}]']);
    expect(frame(0, 1)).toEqual(['1 sky [{"x":0,"y":0},{"x":1,"y":5}]']);
    (fog['turn'].value as THREE.Matrix3).elements[2] = 3;
    (fog['tint'].value as THREE.Color).g = 1;
    fog['on'].value = false;
    fog['fog'].value = new THREE.Vector3(0, 9);
    expect(frame(1, 0, 1).map(said => said.split(' ').slice(0, 2).join(' '))).toEqual(['1 fog', '1 on', '1 tint', '1 turn', '0 fog', '0 on', '0 tint', '0 turn']);
  });

  it('has one value for a name, the last one shared, in the shaders already made too', () => {
    const { renderer, frame } = drawing(['reach']), once = sendOnce(renderer), court = { reach: { value: 1 } };
    once.share(court);
    once.share(court);
    expect(frame(0)).toEqual(['0 reach 1']);
    once.share({ reach: { value: 2 } });
    court.reach.value = 0;
    expect(frame(0)).toEqual(['0 reach 2']);
  });

  it('takes them out of what a material gives three.js, its pictures and its own left', () => {
    const block: Uniforms = { on: { value: 1 }, picture: { value: new THREE.Texture() }, none: { value: null }, many: { value: [new THREE.Texture()] } };
    const mine: Uniforms = { ...block, color: { value: 1 } };
    sendOnce(drawing().renderer).share(block);
    leaveOut(mine);
    expect(Object.keys(mine)).toEqual(['picture', 'none', 'many', 'color']);
  });

  it('leaves a material what it reads by another name: the sky has the very sun its fog has', () => {
    const sun = { value: new THREE.Vector3(0, 1, 0) }, sky: Uniforms = { sun };
    sendOnce(drawing().renderer).share({ fogSun: sun });
    Object.assign(sky, { fogSun: sun });
    leaveOut(sky);
    expect(sky).toEqual({ sun });
  });

  it('leaves all to a renderer that is not three.js\'s own', () => {
    const block: Uniforms = { on: { value: 1 } }, mine = { ...block };
    sendOnce({}).share(block);
    leaveOut(mine);
    expect(mine).toEqual(block);
  });
});
