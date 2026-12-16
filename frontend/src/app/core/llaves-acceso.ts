/**
 * Llaves de acceso (passkeys / WebAuthn): convierte las opciones JSON del servidor (base64url) a lo que pide el
 * navegador y la respuesta del navegador de vuelta a JSON. No usa librerías: solo la API estándar.
 */

/** El navegador puede usar llaves de acceso aquí (contexto seguro: HTTPS o localhost). */
export function llavesDisponibles(): boolean {
  return typeof window !== 'undefined' && window.isSecureContext && 'PublicKeyCredential' in window && !!navigator.credentials;
}

function aBuffer(b64url: string): ArrayBuffer {
  const b64 = b64url.replace(/-/g, '+').replace(/_/g, '/').padEnd(Math.ceil(b64url.length / 4) * 4, '=');
  const bin = atob(b64);
  const bytes = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
  return bytes.buffer;
}

function aB64url(buf: ArrayBuffer | null | undefined): string | null {
  if (!buf) return null;
  const bytes = new Uint8Array(buf);
  let bin = '';
  for (const b of bytes) bin += String.fromCharCode(b);
  return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

interface DescriptorJson { id: string; type: string; transports?: string[] }

function descriptores(lista: DescriptorJson[] | undefined): PublicKeyCredentialDescriptor[] | undefined {
  return lista?.map((d) => ({ ...d, id: aBuffer(d.id), transports: d.transports as AuthenticatorTransport[] | undefined, type: 'public-key' }));
}

/** Crea una llave nueva con las opciones de registro del servidor y devuelve la respuesta lista para enviar. */
export async function crearLlave(opciones: Record<string, unknown>): Promise<unknown> {
  const o = opciones as unknown as PublicKeyCredentialCreationOptions & { challenge: string; user: { id: string; name: string; displayName: string }; excludeCredentials?: DescriptorJson[] };
  const publicKey: PublicKeyCredentialCreationOptions = {
    ...o,
    challenge: aBuffer(o.challenge),
    user: { ...o.user, id: aBuffer(o.user.id) },
    excludeCredentials: descriptores(o.excludeCredentials),
  };
  const c = (await navigator.credentials.create({ publicKey })) as PublicKeyCredential | null;
  if (!c) throw new Error('No se creó la llave.');
  const r = c.response as AuthenticatorAttestationResponse;
  return {
    id: c.id,
    rawId: aB64url(c.rawId),
    type: c.type,
    clientExtensionResults: c.getClientExtensionResults(),
    response: {
      clientDataJSON: aB64url(r.clientDataJSON),
      attestationObject: aB64url(r.attestationObject),
      transports: typeof r.getTransports === 'function' ? r.getTransports() : [],
    },
  };
}

/** Pide al navegador una de las llaves de la persona para este sitio y devuelve la respuesta lista para enviar. */
export async function usarLlave(opciones: Record<string, unknown>): Promise<unknown> {
  const o = opciones as unknown as PublicKeyCredentialRequestOptions & { challenge: string; allowCredentials?: DescriptorJson[] };
  const publicKey: PublicKeyCredentialRequestOptions = {
    ...o,
    challenge: aBuffer(o.challenge),
    allowCredentials: descriptores(o.allowCredentials),
  };
  const c = (await navigator.credentials.get({ publicKey })) as PublicKeyCredential | null;
  if (!c) throw new Error('No se eligió ninguna llave.');
  const r = c.response as AuthenticatorAssertionResponse;
  return {
    id: c.id,
    rawId: aB64url(c.rawId),
    type: c.type,
    clientExtensionResults: c.getClientExtensionResults(),
    response: {
      clientDataJSON: aB64url(r.clientDataJSON),
      authenticatorData: aB64url(r.authenticatorData),
      signature: aB64url(r.signature),
      userHandle: aB64url(r.userHandle),
    },
  };
}

/** El usuario canceló o cerró la ventana del navegador (no es un error que haya que mostrar con alarma). */
export function cancelado(e: unknown): boolean {
  return e instanceof DOMException && (e.name === 'NotAllowedError' || e.name === 'AbortError');
}
