import { Injectable, inject } from '@angular/core';
import { Api, Any } from './api';
const to = (b: ArrayBuffer) => btoa(String.fromCharCode(...new Uint8Array(b))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
const from = (s: string) => Uint8Array.from(atob(s.replace(/-/g, '+').replace(/_/g, '/')), c => c.charCodeAt(0));

@Injectable({ providedIn: 'root' })
export class Passkey {
  private api = inject(Api);
  readonly possible = typeof PublicKeyCredential !== 'undefined';
  async register(deviceName: string) {
    const o = await this.api.post('/auth/passkey/register-options');
    const c = await navigator.credentials.create({ publicKey: { challenge: from(o.challenge), rp: { id: o.rpId, name: 'Touchmark' }, user: { id: from(o.userId), name: o.name, displayName: o.name }, pubKeyCredParams: [{ type: 'public-key', alg: -7 }], authenticatorSelection: { userVerification: 'required', residentKey: 'preferred' }, timeout: 120000, attestation: 'none' } }) as PublicKeyCredential;
    const r = c.response as AuthenticatorAttestationResponse;
    await this.api.post('/auth/passkey/register', { id: to(c.rawId), publicKey: to(r.getPublicKey()!), clientData: to(r.clientDataJSON), authenticatorData: to(r.getAuthenticatorData()), deviceName });
  }
  /** A proof for this decision, or null when the person has no passkey yet. */
  async proof(): Promise<Any | null> {
    const o = await this.api.post('/auth/passkey/options'); if (!o.challenge) return null;
    const c = await navigator.credentials.get({ publicKey: { challenge: from(o.challenge), rpId: o.rpId, allowCredentials: o.ids.map((id: string) => ({ type: 'public-key' as const, id: from(id) })), userVerification: 'required', timeout: 120000 } }) as PublicKeyCredential;
    const r = c.response as AuthenticatorAssertionResponse;
    return { id: to(c.rawId), clientData: to(r.clientDataJSON), authenticatorData: to(r.authenticatorData), signature: to(r.signature) };
  }
}
