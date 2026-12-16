/** Markdown mínimo y seguro para las respuestas: negritas, listas y párrafos (el texto se escapa antes). */
export function markdown(t: string): string {
  const esc = t.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  const enLinea = (s: string) => s.replace(/\*\*(.+?)\*\*/g, '<b>$1</b>').replace(/`([^`]+)`/g, '<code>$1</code>');
  const salida: string[] = [];
  let lista: 'ol' | 'ul' | null = null;
  const cerrar = () => { if (lista) { salida.push(`</${lista}>`); lista = null; } };
  for (const linea of esc.split(/\r?\n/)) {
    const num = /^\s*\d+[.)]\s+(.*)$/.exec(linea);
    const vin = /^\s*[-*•]\s+(.*)$/.exec(linea);
    if (num || vin) {
      const tipo = num ? 'ol' : 'ul';
      if (lista !== tipo) { cerrar(); salida.push(`<${tipo}>`); lista = tipo; }
      salida.push(`<li>${enLinea((num ?? vin)![1])}</li>`);
    } else if (linea.trim()) { cerrar(); salida.push(`<p>${enLinea(linea.trim())}</p>`); }
    else cerrar();
  }
  cerrar();
  return salida.join('');
}
