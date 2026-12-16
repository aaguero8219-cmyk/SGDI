import { describe, expect, it } from 'vitest';
import { llaveServidor } from './push.service';

describe('llaveServidor', () => {
  it('convierte la llave VAPID en base64url a bytes', () => {
    // 0x04 seguido de bytes que en base64 usan «+» y «/» (aquí «-» y «_»).
    const b = llaveServidor('BPv_-w');
    expect(Array.from(b)).toEqual([0x04, 0xfb, 0xff, 0xfb]);
  });
});
