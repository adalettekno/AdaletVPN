# AdaletVPN Windows 0.3.3 — Third-party notices / Üçüncü taraf lisansları

The components below retain their own copyright and license terms. They are distributed as separate, unmodified binaries or a script. AdaletVPN does not impose additional restrictions on the exercise of rights granted by their licenses, including replacement/debugging of compatible LGPL libraries and reverse engineering for that purpose.

Bu bileşenlerin telif ve lisans koşulları kendilerine aittir. AdaletVPN ile birlikte ayrı, değiştirilmemiş DLL veya betik olarak dağıtılır. Lisansların tanıdığı değiştirme, yeniden dağıtım ve uyumlu LGPL kütüphanelerini değiştirme/hata ayıklama haklarına ek sınırlama getirilmez.

## Native components

| Component | Version / evidence | License text in this directory | Upstream source |
|---|---|---|---|
| OpenConnect (libopenconnect-5.dll) | 9.21; version returned by DLL; official installer SHA-256 `6ee9e8eb9bc59ef70bb0717df7f99703f8a2ccd11d8e45d58a61f9a2e6ef7d00` | OpenConnect-LGPL-2.1.txt (LGPL-2.1-only) | https://www.infradead.org/openconnect/download/openconnect-9.21.tar.gz ; https://gitlab.com/openconnect/openconnect/-/tree/v9.21 |
| GnuTLS (libgnutls-30.dll) | 3.8.11, Fedora build `3.8.11-3.fc42`; DLL hash matched | GnuTLS-LGPL-2.1.txt, GnuTLS-GPL-3.0.txt | https://gitlab.com/gnutls/gnutls/-/tree/3.8.11 ; https://www.gnupg.org/ftp/gcrypt/gnutls/v3.8/gnutls-3.8.11.tar.xz |
| GMP (libgmp-10.dll) | 6.3.0; DLL version; Fedora 42 candidate `6.3.0-2.fc42` | LGPL-3.0.txt, GPL-2.0.txt (dual) | https://gmplib.org/download/gmp/gmp-6.3.0.tar.xz |
| Nettle and Hogweed (libnettle-8.dll, libhogweed-6.dll) | 3.7; Fedora 42 candidate 3.7.2-12.fc42 | LGPL-3.0.txt, GPL-2.0.txt (dual) | https://ftp.gnu.org/gnu/nettle/nettle-3.7.2.tar.gz |
| GNU gettext (libintl-8.dll) | 0.23.1, Fedora `0.23.1-2.fc42`; DLL hash matched | LGPL-2.0.txt, OpenConnect-LGPL-2.1.txt, gettext-GPL-3.0.txt | https://ftp.gnu.org/gnu/gettext/gettext-0.23.1.tar.gz |
| libtasn1 (libtasn1-6.dll) | 4.21.0, Fedora `4.21.0-1.fc42`; DLL hash matched | libtasn1-LGPL-2.1.txt, GPL-3.0.txt | https://ftp.gnu.org/gnu/libtasn1/libtasn1-4.21.0.tar.gz |
| LZ4 (liblz4.dll) | 1.9.4; DLL version | LZ4-LICENSE.txt (BSD-2-Clause) | https://github.com/lz4/lz4/tree/v1.9.4 |
| libxml2 (libxml2-2.dll) | 2.12.9; DLL exported version 21209; Fedora candidate `2.12.9-2.fc42` | libxml2-Copyright.txt (MIT) | https://gitlab.gnome.org/GNOME/libxml2/-/tree/v2.12.9 |
| stoken (libstoken-1.dll) | exact version not confirmed; from the OpenConnect Windows installer | stoken-LGPL-2.1.txt (LGPL-2.1-or-later) | https://github.com/stoken-dev/stoken ; https://copr.fedorainfracloud.org/coprs/dwmw2/openconnect/ |
| win-iconv (iconv.dll) | Fedora 42 candidate `0.0.8-14.fc42` | win-iconv-PUBLIC-DOMAIN.txt | https://github.com/win-iconv/win-iconv/tree/v0.0.8 |
| GCC runtime (libgcc_s_seh-1.dll) | embedded GCC 14.2.1 Fedora MinGW 14.2.1-4.fc42 marker | GPL-3.0.txt, GCC-Runtime-Library-Exception-3.1.txt | https://gcc.gnu.org/git.html ; https://src.fedoraproject.org/rpms/mingw-gcc/tree/f42 |
| MinGW-w64 winpthreads (libwinpthread-1.dll) | version resource 1.0.0.0; Fedora 42 candidate `12.0.0-4.fc42` | winpthreads-COPYING.txt, MinGW-w64-COPYING.txt | https://github.com/mingw-w64/mingw-w64/tree/v12.0.0 |
| zlib (zlib1.dll) | 1.3.2, Fedora `1.3.2-1.fc42`; DLL hash matched | zlib-LICENSE.txt | https://github.com/madler/zlib/tree/v1.3.2 |
| vpnc-script-win.js | upstream commit 6cdb2fe2d75be324564fe27ff85a5e1bb17a66b0 embedded in original file | GPL-2.0.txt; original copyright notices preserved in script; source script itself is shipped | https://gitlab.com/openconnect/vpnc-scripts/-/blob/6cdb2fe2d75be324564fe27ff85a5e1bb17a66b0/vpnc-script-win.js |
| Wintun | 0.14.1 | Wintun-LICENSE.txt | https://www.wintun.net/ ; https://git.zx2c4.com/wintun/tag/?h=0.14.1 |

The exact OpenConnect Windows distribution used: https://gitlab.com/openconnect/openconnect/-/jobs/artifacts/v9.21/raw/openconnect-installer-MinGW64-GnuTLS.exe?job=persist-windows-builds-for-tagged-releases . Build recipes: https://gitlab.com/openconnect/build-images . The original Windows installer is not executed by the AdaletVPN build script; the required DLLs and script are extracted.

## Other components

- Pkcs11Interop 5.3.0: Apache-2.0, Pkcs11Interop-LICENSE.txt and Pkcs11Interop-NOTICE.txt. https://github.com/Pkcs11Interop/Pkcs11Interop
- .NET 10.0.14 runtime and Windows Desktop runtime: .NET-Runtime-LICENSE.txt, .NET-Runtime-THIRD-PARTY-NOTICES.txt and .NET-WindowsDesktop-LICENSE.txt. https://github.com/dotnet/runtime/tree/v10.0.14 and https://github.com/dotnet/wpf/tree/v10.0.14 .
- Inno Setup 6.7.4: Inno-Setup-LICENSE.txt. https://jrsoftware.org/isinfo.php ; https://github.com/jrsoftware/issrc .
- AKİS driver is not redistributed. 7-Zip/MSYS2 are build-time tools only and are not in the installer.

## Corresponding source / Karşılık gelen kaynak

See SOURCE-PROVENANCE.md for the exact Fedora source RPM identifiers determined from byte-matched binary RPM headers, remaining candidate builds and checksums. The original license texts are supplied without changing the license terms. A source or link marked as a candidate must not be represented as a verified corresponding source. For public binary distribution, complete the remaining correspondence checks and preserve source availability. This document is a technical inventory, not a claim that all licensing requirements have already been verified.
