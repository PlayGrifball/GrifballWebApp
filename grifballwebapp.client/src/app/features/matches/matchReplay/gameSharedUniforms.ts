/**
 * What the court's materials have in common, sent to the graphics card once a shader instead of once a material. A lit
 * material of the game's has 70 to 90 uniforms, some 60 of them the same for every material of the court: the fog, the
 * sky's light, the reflections, the light probes. three.js goes through all of them each time it goes from one material
 * to the next, a hundred times a frame.
 *
 * A shader keeps what it was sent for as long as it lives. So these are left out of what each material gives three.js
 * (`leaveOut`), and sent here when a shader comes into use, those alone whose value it has not got. The values are
 * looked at once for each drawing (`render`) that has a shader that reads them, so they may be changed freely between two. A name stands for one
 * value in all shaders: the last one shared under it, for good (a Spartan outlives a court, its fog then switched off).
 *
 * Pictures are left to three.js: each material gives all of its pictures their places anew.
 */
interface Uniform { value: unknown }
type Uniforms = Record<string, Uniform>;
interface Setter { setValue(gl: unknown, value: unknown): void }
/** What this asks of the renderer: WebGL's own. */
interface SharedRenderer {
  state: { useProgram(program: object): boolean };
  info: { programs: readonly { program: object, getUniforms(): { map: Record<string, Setter | undefined> } }[] };
  getContext(): unknown;
  render(...drawing: unknown[]): void;
}
const canShare = (renderer: unknown): renderer is SharedRenderer => {
  const asked = renderer as Partial<SharedRenderer> | null;
  return [asked?.render, asked?.getContext, asked?.state?.useProgram].every(f => typeof f === 'function') && Array.isArray(asked?.info?.programs);
};

type Numbers = { elements: ArrayLike<number> } | { r: number, g: number, b: number } | { x: number, y: number, z?: number, w?: number };
/** Whether a value is of numbers alone: one, a vector, a color, a matrix, or several of those. */
const isNumbers = (value: unknown): boolean => {
  if (Array.isArray(value)) return value.length > 0 && value.every(isNumbers);
  if (typeof value !== 'object') return typeof value === 'number' || typeof value === 'boolean';
  return !!value && !('isTexture' in value) && ('elements' in value || 'r' in value || 'x' in value);
};
/** Hands each number of a value to `put`. */
const eachNumber = (value: unknown, put: (number: number) => void): void => {
  if (Array.isArray(value)) for (const one of value) eachNumber(one, put);
  else if (typeof value !== 'object') put(Number(value));
  else {
    const numbers = value as Numbers;
    if ('elements' in numbers) for (let i = 0; i < numbers.elements.length; i++) put(numbers.elements[i]);
    else if ('r' in numbers) {
      put(numbers.r);
      put(numbers.g);
      put(numbers.b);
    } else {
      put(numbers.x);
      put(numbers.y);
      put(numbers.z ?? 0);
      put(numbers.w ?? 0);
    }
  }
};

/** The uniforms that are sent here, and as what: the fog's sun is the sky's own, which the sky's shader reads by another name. */
const apart = new WeakMap<Uniform, Set<string>>();
/** Takes what is sent here out of a material's uniforms: after they were joined to it, before its shader is made. */
export function leaveOut(uniforms: Uniforms = {}): void {
  for (const name of Object.keys(uniforms)) if (apart.get(uniforms[name])?.has(name)) delete uniforms[name];
}

interface Shared { uniform: Uniform, was: number[], /** Another one for each value it has had. */ mark: number }
interface Sent { shared: Shared, to: Setter, mark: number }

export function sendOnce(renderer: unknown) {
  const byName = new Map<string, Shared>();
  /** What each shader has of them, and how far it is up to date. */
  const shaders = new WeakMap<object, { names: number, sent: Sent[], mark: number }>();
  let marks = 0, names = 0, looked = false;

  /** Whether a value is not what it was. */
  const turned = ({ uniform, was }: Shared): boolean => {
    let at = 0, changed = false;
    eachNumber(uniform.value, number => {
      if (was[at] !== number) {
        was[at] = number;
        changed = true;
      }
      at++;
    });
    return changed;
  };

  if (canShare(renderer)) {
    const { state, info } = renderer, use = state.useProgram, render = renderer.render, gl = renderer.getContext();
    /** Which of them a shader reads: looked up when it is first used, and again when more are shared. */
    const read = (program: object) => {
      const map = info.programs.find(one => one.program === program)?.getUniforms().map ?? {};
      return { names, mark: 0, sent: [...byName].flatMap(([name, shared]) => (map[name] ? [{ shared, to: map[name], mark: 0 }] : [])) };
    };
    state.useProgram = program => {
      const other = use.call(state, program);
      let shader = shaders.get(program);
      if (shader?.names !== names) {
        shader = read(program);
        shaders.set(program, shader);
      }
      if (shader.sent.length === 0) return other;
      if (!looked) {
        looked = true;
        for (const shared of byName.values()) if (turned(shared)) shared.mark = ++marks;
      }
      if (shader.mark === marks) return other;
      shader.mark = marks;
      for (const one of shader.sent) {
        if (one.mark === one.shared.mark) continue;
        one.mark = one.shared.mark;
        one.to.setValue(gl, one.shared.uniform.value);
      }
      return other;
    };
    renderer.render = (...drawing) => {
      looked = false;
      render.apply(renderer, drawing);
    };
  }

  return {
    /** These are the same for all materials that have them: to be said before they are joined to any. */
    share(uniforms: Uniforms = {}) {
      if (!canShare(renderer)) return;
      for (const [name, uniform] of Object.entries(uniforms)) {
        if (byName.get(name)?.uniform === uniform || !isNumbers(uniform.value)) continue;
        apart.set(uniform, (apart.get(uniform) ?? new Set()).add(name));
        byName.set(name, { uniform, was: [], mark: ++marks });
        names++;
      }
    },
  };
}
