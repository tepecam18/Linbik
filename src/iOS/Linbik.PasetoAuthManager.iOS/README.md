# Linbik PASETO kimlik doğrulama · iOS

`LinbikPasetoAuth`, Linbik’in ASP.NET PASETO backend’iyle çalışan üçüncü taraf iOS uygulamalarına yönelik Swift paketidir. Minimum sürüm iOS 15’tir.

## Linbik Mobil ile giriş

Giriş süresince aynı `LinbikPasetoAuthClient` örneğini sakla. SwiftUI’da kök görünüme `.onOpenURL { url in _ = client.handleCallback(url) }` ekle. UIKit’te gelen URL’yi `scene(_:openURLContexts:)` içinde aynı metoda ilet. Uygulamanın URL Types ayarındaki şema ve backend’deki `RedirectUri`, istemcinin `callbackURL` adresiyle eşleşmeli.

`try await client.signIn(presentationAnchor: window, prefersLinbikApp: true)` çağrısı giriş bağlantısını iOS’a Universal Link olarak verir. Linbik Mobil bağlantıyı açarsa onay o uygulamada tamamlanır. iOS bağlantıyı açamazsa SDK aynı URL ile web girişini başlatır. Kullanıcı onay vermeden geri döndüğünde giriş görevini `Task.cancel()` ile sonlandırabilirsin. Yalnızca web oturumu kullanan entegrasyonlar `signIn(presentationAnchor:)` çağrısını kullanabilir.

Backend çağrılarını kendisi yapan ve bugün `LinbikWebAuthentication.authenticate` kullanan uygulamalar da aynı akışı kullanabilir. Hesap yöneticisinde bir `LinbikAppAuthentication(callbackURL:)` örneği sakla. Buraya kayıtlı tam dönüş adresini ver (ör. `com.example.linbikauth://oauth/callback`). Girişi `try await authentication.authenticate(redirectPath, presentationAnchor: window)` ile başlat ve uygulamaya gelen URL’leri aynı örneğin `handleCallback(_:)` metoduna ilet. Metot `false` dönerse uygulamanın diğer bağlantı işleyicileri URL’yi değerlendirebilir. Backend kod değişimini `authenticate` sonucuyla bir kez tamamla.

## Backend olmadan test

Repo kökünde `swift test` çalıştır. Testler `URLProtocol` ile giriş, callback, oturum yenileme ve çıkış yanıtlarını taklit eder. Geçersiz dönüş adresini ve süresi dolmuş giriş yanıtını da sınar. Tarayıcı dönüşü ve gerçek çerez aktarımı için test backend’iyle iOS doğrulaması gerekir.

## Örnek iOS uygulaması

1. Xcode’da SwiftUI kullanan, iOS 15 veya üstünü hedefleyen bir iOS App projesi oluştur. Örnek Bundle ID olarak `com.example.linbikauth` kullanabilirsin.
2. **File → Add Package Dependencies → Add Local** yoluyla Linbik repo kökünü seç ve `LinbikPasetoAuth` ürününü uygulama hedefine ekle.
3. Projenin ürettiği `App` ve `ContentView` dosyaları yerine [örnek SwiftUI dosyasını](Example/LinbikAuthExampleApp.swift) uygulama hedefine ekle.
4. Uygulama hedefinin **Info → URL Types** bölümünde `com.example.linbikauth` URL şemasını ekle. Linbik istemcisinin `RedirectUri` alanına `com.example.linbikauth://oauth/callback` yaz. Şemayı değiştirirsen hem uygulama hedefinde hem örnek Swift dosyasında aynı değeri kullan.
5. ASP.NET backend’inde `Linbik:Clients` listesine `Name: "MobileIos"`, `ActionResultType: "Json"` ve eşleşen `ClientId` değerini gir. `RedirectUri` tarayıcıdan iOS’a dönüşü sağlar. `/api/linbik/callback` ise iOS paketinin çağırdığı HTTPS backend endpoint’idir. `AutoUpdateRedirectUri` veya otomatik provisioning kullanıyorsan iOS dönüş adresinin korunduğunu doğrula.
6. Örnek uygulamayı çalıştır, HTTPS backend adresini gir ve **Sign in with Linbik** düğmesine bas.

## Oturum ve yayınlama

Paket varsayılan olarak `URLSession.shared` kullanır. Uygulamanın korumalı API çağrıları, girişte alınan `HttpOnly` oturum çerezlerini kullanabilmek için aynı oturumla veya aynı çerez deposunu kullanan bir oturumla yapılmalı. Özel bir `URLSession` verirsen çerez kabulü ve gönderimi açık olmalı.

`Package.swift` repo kökündedir. Uzak kurulum için değişiklikleri içeren yeni bir Git etiketi yayınlandığında Xcode’da paket adresi olarak Linbik Git deposunu kullan.
