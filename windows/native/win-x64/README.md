# Windows yerel bileşenleri

`windows/tools/Get-OpenConnect.ps1`, resmi OpenConnect 9.21 GnuTLS x64
kurucusunu **çalıştırmadan** açar; DLL dosyalarını ve `vpnc-script-win.js`
dosyasını buraya alır. Resmi, dijital imzalı Wintun 0.14.1 x64 DLL'i de eklenir.
Wintun ZIP dosyasının üreticinin yayımladığı SHA-256 özeti ve DLL imzası doğrulanır.

Arşiv çıkarmak için MSYS2'nin 7-Zip paketi ve kendi bağımlılıkları yalnızca
`.tools/msys2` altında kullanılır. MSYS2 araçları uygulama paketine dahil edilmez.
Paket özetleri MSYS2 HTTPS paket dizinindeki SHA-256 değerleriyle karşılaştırılır.

İndirilen dosyalar Git'e eklenmez. `sources.json` indirme kaynaklarını ve
arşiv özetlerini kaydeder. Yeniden üretilebilir dağıtım için bu dosya ve
indirilen arşivler sürümle birlikte ayrıca saklanmalıdır.

Kaynaklar:

- https://www.infradead.org/openconnect/packages.html
- https://gitlab.com/openconnect/openconnect/-/tags/v9.21
- https://www.wintun.net/
- https://repo.msys2.org/mingw/mingw64/

Kaynak kodu ve lisans erişimi:

- OpenConnect: LGPL-2.1; https://gitlab.com/openconnect/openconnect/-/tree/v9.21
- GnuTLS ve bağımlılıklarının kaynak/lisans bilgileri resmi OpenConnect Windows
  dağıtımının derleme girdilerindedir: https://gitlab.com/openconnect/build-images
- Wintun: imzalı DLL'in dağıtım koşulları `licenses/Wintun-LICENSE.txt` içindedir.

Bu klasörün varlığı gerçek kart, PIN, UYAP veya ağ temizliği testlerinin geçtiği
anlamına gelmez. Genel dağıtım öncesinde tüm bağımlılıkların lisans metinleri,
karşılık gelen kaynak kodu erişimi ve uygulama/kurucu imzalama tamamlanmalıdır.

Dağıtıma eklenecek lisans metinleri ve doğrulama durumu: [third-party/NOTICE.md](../../third-party/NOTICE.md), [SOURCE-PROVENANCE.md](../../third-party/SOURCE-PROVENANCE.md).
