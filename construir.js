// Une src/ en un solo index.html (el artifact se publica como un archivo).
// Uso: node construir.js
const fs = require('fs');
const path = require('path');
const src = path.join(__dirname, 'src');
const leer = (f) => fs.readFileSync(path.join(src, f), 'utf8');
const css = ['tokens.css', 'base.css', 'extra.css'].map(leer).join('\n');
const js = fs.readdirSync(src).filter((f) => f.endsWith('.js')).sort().map(leer).join('\n');
const html = leer('shell.html').replace('/*@@CSS@@*/', () => css).replace('/*@@JS@@*/', () => js);
fs.writeFileSync(path.join(__dirname, 'index.html'), html);
console.log('index.html', Buffer.byteLength(html), 'bytes');
