export interface LineaDiff { tipo: 'igual' | 'agregada' | 'quitada'; texto: string; }

/**
 * Diferencias por líneas (subsecuencia común más larga). Para textos muy largos compara solo las primeras líneas y lo indica.
 */
export function diferencias(a: string, b: string, maximo = 3000): { lineas: LineaDiff[]; recortado: boolean } {
  const la = a.replace(/\r\n/g, '\n').split('\n');
  const lb = b.replace(/\r\n/g, '\n').split('\n');
  const recortado = la.length > maximo || lb.length > maximo;
  const x = la.slice(0, maximo);
  const y = lb.slice(0, maximo);
  const n = x.length;
  const m = y.length;
  // Tabla de longitudes desde el final (memoria O(n·m) acotada por «maximo»).
  const lcs: Uint16Array[] = Array.from({ length: n + 1 }, () => new Uint16Array(m + 1));
  for (let i = n - 1; i >= 0; i--)
    for (let j = m - 1; j >= 0; j--)
      lcs[i][j] = x[i] === y[j] ? lcs[i + 1][j + 1] + 1 : Math.max(lcs[i + 1][j], lcs[i][j + 1]);
  const lineas: LineaDiff[] = [];
  let i = 0, j = 0;
  while (i < n && j < m) {
    if (x[i] === y[j]) { lineas.push({ tipo: 'igual', texto: x[i] }); i++; j++; }
    else if (lcs[i + 1][j] >= lcs[i][j + 1]) { lineas.push({ tipo: 'quitada', texto: x[i] }); i++; }
    else { lineas.push({ tipo: 'agregada', texto: y[j] }); j++; }
  }
  while (i < n) lineas.push({ tipo: 'quitada', texto: x[i++] });
  while (j < m) lineas.push({ tipo: 'agregada', texto: y[j++] });
  return { lineas, recortado };
}
