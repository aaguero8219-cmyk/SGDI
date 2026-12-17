import { Injectable, signal } from '@angular/core';

/** Archivo armado en otra pantalla (por ejemplo, las fotos de la cámara convertidas en PDF) que la captura toma al abrirse. */
@Injectable({ providedIn: 'root' })
export class CapturaPendiente {
  private readonly archivo = signal<File | null>(null);
  dejar(f: File): void { this.archivo.set(f); }
  tomar(): File | null { const f = this.archivo(); this.archivo.set(null); return f; }
}
