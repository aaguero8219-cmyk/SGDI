/**
 * Corrección de perspectiva para fotos de documentos: con las cuatro esquinas de la hoja en la foto se calcula la homografía
 * que la lleva a un rectángulo y se remuestrea la imagen (bilineal). Todo ocurre en el navegador: la foto no sale del teléfono
 * hasta que la persona arma el PDF.
 */
export interface Punto { x: number; y: number }

/** Resuelve A·x = b (8×8) por eliminación gaussiana con pivoteo parcial. */
function resolver(a: number[][], b: number[]): number[] {
  const n = b.length;
  const m = a.map((fila, i) => [...fila, b[i]]);
  for (let c = 0; c < n; c++) {
    let p = c;
    for (let f = c + 1; f < n; f++) if (Math.abs(m[f][c]) > Math.abs(m[p][c])) p = f;
    if (Math.abs(m[p][c]) < 1e-12) throw new Error('Las esquinas no forman un cuadrilátero válido.');
    [m[c], m[p]] = [m[p], m[c]];
    for (let f = c + 1; f < n; f++) {
      const k = m[f][c] / m[c][c];
      for (let j = c; j <= n; j++) m[f][j] -= k * m[c][j];
    }
  }
  const x = new Array<number>(n).fill(0);
  for (let f = n - 1; f >= 0; f--) {
    let s = m[f][n];
    for (let j = f + 1; j < n; j++) s -= m[f][j] * x[j];
    x[f] = s / m[f][f];
  }
  return x;
}

/** Homografía 3×3 (en fila, h33 = 1) que lleva cada punto de `de` a su par en `a`. */
export function homografia(de: readonly Punto[], a: readonly Punto[]): number[] {
  if (de.length !== 4 || a.length !== 4) throw new Error('Se necesitan cuatro puntos.');
  const A: number[][] = [];
  const b: number[] = [];
  for (let i = 0; i < 4; i++) {
    const { x, y } = de[i];
    const { x: u, y: v } = a[i];
    A.push([x, y, 1, 0, 0, 0, -u * x, -u * y]); b.push(u);
    A.push([0, 0, 0, x, y, 1, -v * x, -v * y]); b.push(v);
  }
  return [...resolver(A, b), 1];
}

export function aplicar(h: readonly number[], p: Punto): Punto {
  const w = h[6] * p.x + h[7] * p.y + h[8];
  return { x: (h[0] * p.x + h[1] * p.y + h[2]) / w, y: (h[3] * p.x + h[4] * p.y + h[5]) / w };
}

const dist = (a: Punto, b: Punto) => Math.hypot(a.x - b.x, a.y - b.y);

/** Tamaño del rectángulo de salida (esquinas en orden: sup. izq., sup. der., inf. der., inf. izq.), limitado a `maximo` px. */
export function tamanoSalida(q: readonly Punto[], maximo = 2000): { ancho: number; alto: number } {
  let ancho = Math.max(dist(q[0], q[1]), dist(q[3], q[2]));
  let alto = Math.max(dist(q[0], q[3]), dist(q[1], q[2]));
  const k = Math.min(1, maximo / Math.max(ancho, alto));
  ancho = Math.max(1, Math.round(ancho * k));
  alto = Math.max(1, Math.round(alto * k));
  return { ancho, alto };
}

/** Esquinas propuestas al abrir una foto: un margen del 6 % por lado. */
export function esquinasIniciales(ancho: number, alto: number): Punto[] {
  const mx = ancho * 0.06, my = alto * 0.06;
  return [{ x: mx, y: my }, { x: ancho - mx, y: my }, { x: ancho - mx, y: alto - my }, { x: mx, y: alto - my }];
}

/** Ordena cuatro puntos cualesquiera como sup. izq., sup. der., inf. der., inf. izq. */
export function ordenar(p: readonly Punto[]): Punto[] {
  const suma = [...p].sort((a, b) => a.x + a.y - (b.x + b.y));
  const resta = [...p].sort((a, b) => a.y - a.x - (b.y - b.x));
  return [suma[0], resta[0], suma[3], resta[3]];
}

/** Endereza la región `quad` de `src` en una imagen de `ancho`×`alto` (muestreo bilineal). */
export function enderezar(src: ImageData, quad: readonly Punto[], ancho: number, alto: number): ImageData {
  const h = homografia([{ x: 0, y: 0 }, { x: ancho - 1, y: 0 }, { x: ancho - 1, y: alto - 1 }, { x: 0, y: alto - 1 }], quad);
  const out = new ImageData(ancho, alto);
  const s = src.data, d = out.data, W = src.width, H = src.height;
  for (let v = 0; v < alto; v++) {
    for (let u = 0; u < ancho; u++) {
      const w = h[6] * u + h[7] * v + h[8];
      let x = (h[0] * u + h[1] * v + h[2]) / w;
      let y = (h[3] * u + h[4] * v + h[5]) / w;
      x = Math.min(Math.max(x, 0), W - 1.001);
      y = Math.min(Math.max(y, 0), H - 1.001);
      const x0 = x | 0, y0 = y | 0, fx = x - x0, fy = y - y0;
      const i00 = (y0 * W + x0) * 4, i10 = i00 + 4, i01 = i00 + W * 4, i11 = i01 + 4;
      const o = (v * ancho + u) * 4;
      for (let c = 0; c < 3; c++) {
        const a = s[i00 + c] + (s[i10 + c] - s[i00 + c]) * fx;
        const b = s[i01 + c] + (s[i11 + c] - s[i01 + c]) * fx;
        d[o + c] = a + (b - a) * fy;
      }
      d[o + 3] = 255;
    }
  }
  return out;
}

/**
 * Filtro «documento»: escala de grises, fondo blanco y tinta oscura. Estira el rango entre los percentiles 2 y 90 (el papel
 * ocupa la mayor parte de la hoja) y aclara un poco los medios tonos, para que la foto se lea como una copia escaneada.
 */
export function filtroDocumento(img: ImageData): void {
  const d = img.data;
  const hist = new Array<number>(256).fill(0);
  const n = d.length / 4;
  for (let i = 0; i < d.length; i += 4) {
    const g = (d[i] * 299 + d[i + 1] * 587 + d[i + 2] * 114) / 1000;
    d[i] = d[i + 1] = d[i + 2] = g;
    hist[g | 0]++;
  }
  const percentil = (p: number) => { let acum = 0; for (let v = 0; v < 256; v++) { acum += hist[v]; if (acum >= n * p) return v; } return 255; };
  const negro = percentil(0.02), blanco = Math.max(percentil(0.9), negro + 1);
  const tabla = new Uint8ClampedArray(256);
  for (let v = 0; v < 256; v++) {
    const t = Math.min(1, Math.max(0, (v - negro) / (blanco - negro)));
    tabla[v] = 255 * Math.pow(t, 0.8);
  }
  for (let i = 0; i < d.length; i += 4) d[i] = d[i + 1] = d[i + 2] = tabla[d[i] | 0];
}
