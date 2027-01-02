# Windows 0.3.3 source provenance — 2027-01-02

The four binary RPMs below were obtained directly from Fedora's official archive, extracted without execution, and compared against the AdaletVPN DLL SHA-256 values. Their source RPM names were read from RPM tag 1044 (SOURCERPM). Fedora source RPMs include upstream source, packaging spec and downstream patches. The source archive locations below are derived from the verified source RPM identifiers and Fedora's published archive structure; source archives have not yet been downloaded in this environment.

| Confirmed binary RPM | SOURCE RPM | Original source archive directory |
|---|---|---|
| mingw64-gnutls-3.8.11-3.fc42.noarch.rpm | gnutls-3.8.11-3.fc42.src.rpm | https://archives.fedoraproject.org/pub/archive/fedora/linux/updates/42/Everything/source/tree/Packages/g/ |
| mingw64-libtasn1-4.21.0-1.fc42.noarch.rpm | mingw-libtasn1-4.21.0-1.fc42.src.rpm | https://archives.fedoraproject.org/pub/archive/fedora/linux/updates/42/Everything/source/tree/Packages/m/ |
| mingw64-zlib-1.3.2-1.fc42.noarch.rpm | mingw-zlib-1.3.2-1.fc42.src.rpm | https://archives.fedoraproject.org/pub/archive/fedora/linux/updates/42/Everything/source/tree/Packages/m/ |
| mingw64-gettext-0.23.1-2.fc42.noarch.rpm | mingw-gettext-0.23.1-2.fc42.src.rpm | https://archives.fedoraproject.org/pub/archive/fedora/linux/releases/42/Everything/source/tree/Packages/m/ |

Binary archive directories:
- https://archives.fedoraproject.org/pub/archive/fedora/linux/updates/42/Everything/x86_64/Packages/m/
- https://archives.fedoraproject.org/pub/archive/fedora/linux/releases/42/Everything/x86_64/os/Packages/m/

## Remaining corresponding-build checks

The Fedora release directory lists the following plausible candidates; they have NOT been byte-matched against the original DLLs. Download the candidate binary RPM, extract without running any binaries, match the DLL SHA-256 against NATIVE-SHA256.txt, and read the SOURCE RPM identifier from the RPM metadata. Obtain and preserve the matching source RPM and its build files. Do not substitute a different build without identifying it as such.

- mingw64-gmp-6.3.0-2.fc42.noarch.rpm
- mingw64-nettle-3.7.2-12.fc42.noarch.rpm
- mingw64-libxml2-2.12.9-2.fc42.noarch.rpm
- mingw64-libgcc-14.2.1-4.fc42.x86_64.rpm
- mingw64-win-iconv-0.0.8-14.fc42.noarch.rpm
- mingw64-winpthreads-12.0.0-4.fc42.noarch.rpm

LZ4 1.9.4 and stoken appear to originate from the upstream Windows build's additional COPR repository; their exact source RPM/patch correspondence (and stoken version) was not verified. Upstream source and build repository references are in NOTICE.md. The original OpenConnect upstream v9.21 source tarball and CI/build-image recipes must be preserved together with the corresponding dependency sources. This is a pending item, not a verified source bundle.

The first four confirmed binary packages are listed separately to avoid claiming confirmation for the remaining items. The installed DLLs have not been modified by this documentation update.
