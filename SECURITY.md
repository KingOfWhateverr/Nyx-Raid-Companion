# Security Policy

## Scope & Architecture

Nyx Raid Companion inherits the SPT HTTP server's bind address, which defaults to localhost (`127.0.0.1`).
The Raid Board endpoints are unauthenticated and intended for a single user. Binding SPT to a LAN interface
exposes profile status, notes, pins, and the index rebuild endpoints to devices on that LAN.

The mod makes zero outbound network requests and collects no analytics or telemetry.

## Reporting a Vulnerability

Please do not open public GitHub issues for suspected security vulnerabilities.

Report vulnerabilities privately via GitHub Security Advisories:

- [Report a vulnerability](https://github.com/KingOfWhateverr/Nyx-Raid-Companion/security/advisories/new)

When reporting, please include:

- A description of the issue and potential impact
- Mod version and SPT version
- Steps or a proof of concept to reproduce the behavior
