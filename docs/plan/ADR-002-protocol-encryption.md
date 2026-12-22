# ADR-002 — Protocol encryption

Status: **proposed** (19 Dec 2026)

## Context

Finding of S0-04 (PR #7): our server **encrypts nothing**.

- It does not do the key exchange of the original protocol (GC/CG 0xFB, GC 0xFA).
- The XTEA keys of `LoginRequest.EncryptKey` and `TokenLogin.Xteakeys` are read and ignored.
- The sequence byte of the CG packets is read and discarded without validation (`PacketReader`).
- Result: the password (in `LoginRequest`) and the login token (in `TokenLogin`) travel in clear.
  At rest the password is protected (BCrypt), but anyone on the path (public Wi-Fi, ISP,
  a compromised machine on the network) reads both.
- Before S1-13 the token only expired after 30 s **until its first use**: `TokenLoginHandler` removed its
  TTL (`PersistAsync`) and `PongHandler` renewed it, and whoever captured a clear `TokenLogin` opened
  another connection **while the victim was online**. **Since S1-13** the token is single-use: the
  `TokenLoginHandler` deletes it on accepting (`DelAsync`, only the one that deletes gets the session) and the end of the
  session, in any phase, deletes `account:token`. So as not to break the transitions between cores,
  `Warp` issues the same key again (30 s, single-use) **before** sending the packet
  (`SessionKeys.ReissueSessionKeyForWarpAsync`). Since S1-21 the token is also bound to the IP of the
  socket that logged in on auth (IPv4 mapped to IPv6 normalized; no proxy headers, which the client
  does not send), and `Warp` reissues it with the IP of the same connection: a `TokenLogin` from another IP is refused
  before the key is consumed. Whoever is behind the same NAT as the victim can still use
  a key captured within the 30 s of the login or of a warp; only option B closes that.
  Cases where the client's IP legitimately changes and the `TokenLogin` is refused (the player logs
  in again through auth):
  - **NAT hairpin between cores:** if auth or one core is reached by a public address and another
    core by the local network (the same router with and without hairpin), the server sees the public IP on one connection and the
    private one on the other. The cores and auth must all be advertised through the same path (`AdvertisedIpAddress`).
  - **CGNAT without "paired" pooling:** the operator may give a different public IP to each TCP connection of the
    same client (auth, game, warp). RFC 6888 recommends "paired" pooling (the same external IP for the
    same internal IP), but not all operators do it.
  - **Temporary IPv6 (RFC 8981) in long sessions:** the system changes the source address periodically;
    a warp after the change arrives from another IP. With the listener on IPv4 only (the case today) this does not happen.
  If these cases show up in production, the alternative is to compare only the prefix (/24 on IPv4, /64 on IPv6),
  which is decided with data on how many `TokenLogin` are refused because of the IP.
- The logs also expose secrets today, regardless of the cipher (rule 8): the `IN:`/`OUT:` debug logs
  (`PacketReader.cs`, around lines 94-100, and `Connection.cs`, around 172-177)
  serialize the whole packet as JSON, with the `LoginRequest` password and the tokens of `TokenLogin`
  and `LoginSuccess` (changing `ToString()` is not enough, these logs do not use it); and the Warning in
  `TokenLoginHandler.cs` (around line 64) records the account's **valid** token (`validSession`),
  active at the default level. Fixed in S1-13: packets with secrets implement
  `ISensitivePacket` and the `IN:`/`OUT:` logs only show the type; the unknown-header dump only shows the
  size; the `TokenLoginHandler` Warnings no longer carry keys.

## What the original protocol does

1. The server starts the exchange: after a valid handshake it sends a GC 0xFB packet with its public data; the client
   answers with a CG 0xFB, the server sends GC 0xFA, turns the cipher on and only then changes phase.
2. The exchange is a Diffie-Hellman over a 1024-bit group (about 80 bits of security). **There is no server
   authentication**, and the cipher is a stream of one of 14 algorithms in CTR mode **with no MAC** (no integrity).
3. If the server never sends 0xFB, the cipher never turns on and the connection stays in clear. This is what our server
   does today.
4. The sequence byte of the CG packets comes from a fixed table; our server reads it and discards it (validating it
   would protect nothing against someone using a real client, because bots and injectors send through the same path).

The protocol divergences in dispute (Attack 8 vs 48 bytes, AttackBroadcast 0xDC, HackCheck 255/256, ShopItem price
4/8 bytes) are listed in `docs/qa/reference-client-validation.md`.

## Options

### A. Stay in clear (current state)

Do not start the exchange. A client that has its exchange turned off falls back to a known fixed key, which is why option A means not starting it.

- Cost: zero.
- Risk: password and token readable by anyone on the path. Unacceptable on a server open to the internet; acceptable
  in development, LAN and E2E tests **only with test accounts** (on the LAN, shared Wi-Fi included, anyone on the
  same network reads the password).

### B. The original exchange and its cipher on the server

Packets 0xFB/0xFA, the Diffie-Hellman exchange, derivation of keys and algorithm, and a CTR cipher per direction on each
connection.

- Cost: L. .NET only ships AES and 3DES; the other algorithms need a new dependency, and every one of the 14 is needed,
  because each direction draws its own (a missing algorithm fails a share of the connections).
- Layout per mode: with the cipher on, the sequence byte is also sent in the Pong, so the packet has to be read according
  to the cipher state.
- The keys and the choice of algorithm come straight from the bytes of the shared secret, with no key derivation.
- Limits: without server authentication an active attacker on the path does man-in-the-middle; without a MAC, encrypted
  traffic can be altered blindly. It is obfuscation, not modern security.

### C. TLS or a tunnel in front of the server

For internal connections (auth to game, MySQL, Valkey) it is the right option. For players it does not work on its own,
because the game client does not speak TLS.

### D. A modern authenticated cipher negotiated between the client and the server

For example ECDH with the server's public key pinned by the client, and AES-GCM. It gives real security at login
(an authenticated server and integrity), and the protocol can be simpler. It needs a client that supports it: a server
that requires it refuses the others, and a client without it can still connect when the mode allows it. This is the
route of [ADR-005](ADR-005-negotiated-cipher.md).

## Decision criterion

The **server adapts to the clients by default** (rule 4: the client is the contract). A cipher that needs support from
the client is optional by configuration (`Off`, `Optional`, `Required`) and is only made mandatory when the gain cannot
be had on the server alone. For the protocol divergences, the reference is the layout captured from the real client (S0-02),
never a guess; each packet gets a byte test (S0-09) that pins it.

## Recommendation

1. **Now (development): option A**, documented as insecure.
2. **Server mitigations that do not depend on the client** (now):
   - logs without password or token **at every level**: the debug `IN:`/`OUT:` omit or mask `LoginRequest`,
     `TokenLogin` and `LoginSuccess`, the `TokenLoginHandler` Warning stops recording the `validSession` and the
     `TokenLogin` `ToString()` stops including the `Key` (rule 8; done in S1-13);
   - a single-use token, invalidated on disconnect and reissued by `Warp` before the packet leaves (done in S1-13) and
     bound to the connection's IP (done in S1-21);
   - a limit on attempts per IP and per account, also counting invalid `TokenLogin`.
3. **Before the open beta:** a mandatory cipher in production. The new dependency (BouncyCastle or equivalent) for option B is approved by this ADR if the S2-12 spike confirms the 14 algorithms. The route is the negotiated cipher of
   [ADR-005](ADR-005-negotiated-cipher.md) (option D). Option B applies again only if we want to accept a client that
   does not know it.
4. **Option C only on internal connections** (auth/game/DB/Valkey), when there is a deploy outside a private network.

Backlog items: S0-12 (confirm the clear path and capture the 0xFB/0xFA exchange), S2-12 and S2-13 (option B, postponed
by ADR-005), S2-14 (TLS on internal connections) and S2-27 (the negotiated cipher, done).

## Consequences

- Until there is a mandatory cipher, none of our servers should accept players outside a trusted network.
- On development servers, only test accounts: no tester uses a password they use anywhere else.
- The headless client has to speak both modes (clear and encrypted).
