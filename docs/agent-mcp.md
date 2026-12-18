# Agent ile doğrudan MCP erişimi

Servis sahibi Linbik’te **Servisler → servis → MCP ve Agent erişimi** bölümüne servisin HTTP veya HTTPS MCP adresini ve asistan için açıklamasını girer. İşlem bazında kısıtlama gerekiyorsa desteklenen izinleri de ekler. Kaydedilen adres servis ile aynı origin üzerinde olmalıdır. Agent, Delegated ve Apps token’ları aynı servisin etkin Ed25519 anahtarıyla imzalanır. SDK akışı imzalı `token_type` alanından belirler.

ASP.NET Core servisinde `Linbik.Server.Mcp` projesini veya dağıttığınız NuGet paketini referans alın. Mevcut Linbik ayarlarında `Linbik:PublicKey`, servisin bağlayıcıdan erişilebilen MCP adresi için `Agent:McpUrl` kullanılır. Örnek kurulum:

```csharp
using Linbik.Server.Mcp;

builder.Services.AddLinbikMcp(builder.Configuration["Agent:McpUrl"]!);
// Mevcut AddControllers() veya AddLinbikSlices() kaydınızı kullanın.
// builder.Build() sonrasında:
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
// Controller veya slice rotalarınızı her zamanki gibi eşleyin.
app.MapLinbikMcp();
```

Controller action için `[LinbikAgentAuthorize]` veya `[LFlowAuthorize(LinbikDefaults.Flows.Agent)]` ekleyin. Slice için örneğin `[LFlow(LinbikFlow.Self, LinbikFlow.Agent)]` kullanın. SDK açıkça Agent bildiren işlemleri keşfeder. Anonim bir HTTP action’ını MCP aracı olarak sunmak için aynı action üzerinde `[AllowAnonymous]` ve `[LinbikAgent]` kullanın. Doğrudan HTTP erişimi anonim kalır. MCP üzerinden araç listelemek ve çağırmak için geçerli bir Agent token’ı gerekir. Tek başına `[AllowAnonymous]` keşif için yeterli değildir. Controller üzerinde sınıf düzeyindeki Agent bildirimi action'lara uygulanır. Standalone modunda mevcut `UseLinbikStandaloneFlows()` çağrısını authentication ve authorization arasına koyun. Açık Agent bildirimiyle standalone iş rotası `/api/agent/...` altında oluşur. Controller araç adını HTTP rotasının `Name` alanıyla belirleyebilirsiniz. Slice araç adı varsayılan olarak slice adıdır. Araç açıklaması endpoint açıklaması veya özetinden gelir.

Araç girdileri ASP.NET Core API Explorer'daki route, query ve JSON body parametrelerinden türetilir. JSON gövdesi parametre adı altında gönderilir. Form, dosya ve istemcinin özel HTTP başlığı göndermesini gerektiren operasyonlar bu sürümde keşfedilmez. Araç çağrısı servis içinde aynı HTTP işleme zincirini, endpoint politikalarını ve model doğrulamasını çalıştırır. SDK, seçilen profilin kimliğini `LActor.AsAgent.UserId` ve `IUserBearingActor.UserId` üzerinden verir. Agent aktöründe kullanıcı adı ve görünen ad boştur. Kaynak sahipliğini ve servis işlem izinleri kullanıyorsa gereken scope'u normal endpoint'te kontrol edin. Controller örneği `examples/AgentMcp` projesindedir.

Kullanıcı **Profiller → profil → Agent bağlantıları** bölümünden servisi seçer. Servis işlem izinleri yayımlıyorsa seçilen işlemleri daraltabilir. Anahtarı bir kez kopyalar. Aynı ekranda izinleri düzenleyebilir veya bağlantıyı kaldırabilir.

## MCP istemcisini bağlama

Agent bağlantıları ekranında **Kurulum** düğmesini açın. Asistanın çalıştığı bilgisayarda Node.js 22+ ve npm bulunmalıdır. Claude Desktop ayarlarını kopyalayın veya diğer stdio istemcileri için ekranda gösterilen komut, argüman ve ortam değişkenlerini girin. İstemci, sürümlü npm paketini Linbik web uygulamasının `/downloads/` adresinden npx ile alır. Windows için rehber `cmd /d /c npx` başlatıcısını kullanır. Kayıtlı bağlantı için şablondaki anahtar değerini önceden sakladığınız API anahtarıyla doldurun.

Yerel Compose ortamında token adresi `http://localhost:5461/api/agent/tokens` olabilir. Uzak Linbik token API’si HTTPS gerektirir. MCP servisi HTTP kullanıyorsa panel uyarı gösterir ve kayda izin verir. Örneğin temel adres `http://localhost:4002` ise MCP adresi `http://localhost:4002/mcp` olabilir. Buradaki localhost bağlayıcının çalıştığı cihazdır.

### Yerel paket hazırlığı

`src/Web/linbik-agent-connector` dizininde aşağıdaki komutları çalıştırın. Yayımlanmış sürümün dosyasını değiştirmeyin. Sonraki sürümlerde önce `npm version patch --no-git-tag-version` ile paket ve kilit dosyasını güncelleyin.

```sh
npm ci
npm run release:local
```

Komut TGZ paketini açıp test eder. Başarılı olursa paketi komşu PTTS deposundaki `src/Clients/Linbik.App/public/downloads` dizinine kopyalar ve `AgentConnectionSetup.vue` bağlantısını günceller. Eski sürümleri koruyun. PTTS farklı konumdaysa `npm run release:local -- <Linbik.App-dizini>` kullanın.

### Dağıtım sonrası

Web uygulamasını ve Leptudo API’yi yayımlayın. Aynı bağlayıcı dizininde `node update-codex.js` çalıştırın. İsteğe bağlı ilk argüman Linbik.App dizinidir. Komut linbik.com üzerindeki paketi yönlendirmesiz indirir ve yerel arşivle bayt bayt karşılaştırır. Eşleşirse Codex ayarlarındaki linbik ve leptudo sunucularının tek satırlık `args` alanlarında bulunan sürümlü linbik.com adreslerini günceller. Codex’i yeniden başlatın. Diğer istemcilerin kurulum adreslerini de yeni sürüme taşıyın.

Araç listesini ve `GetProjectContext` yanıtını kontrol edin. Bir test işinde `ReportProgress` için benzersiz bir `reportId` gönderin. Yanıttaki `progress.reportId` ve proje bağlamındaki `recentProgress` kaydını karşılaştırın. Aynı girdilerle tekrar çağırınca tek kayıt kalmalıdır.

| Ayar | Değer |
|---|---|
| `LINBIK_AGENT_TOKEN_URL` | Linbik API’nin tam HTTPS adresi, örneğin `https://api.example.com/api/agent/tokens` |
| `LINBIK_AGENT_KEY` | Seçilen profil için oluşturulan Agent API key |

Bağlayıcı katalog ve token’ları bellekte tutar. MCP araçlarını doğrudan ilgili servislerden listeler ve çağırır. Aynı adlı araçları servis kimliğine göre ayrıştırır. Token süresi dolmadan yeni katalog alır.

## Bağlantı kesilirse

1.0.2 sürümünde stdio bağlantısı ve araç adları ana süreçte kalır. HTTP alt süreci kapanırsa bekleyen işlemlerin sonucu belirsiz olarak bildirilir. Bağlayıcı işlemleri otomatik tekrarlamaz. Sonraki çağrı yeni bir alt süreçte katalog ve token alır. Yazmayı tekrarlamadan önce kaydı servisten kontrol edin. Ana süreç veya istemcinin stdio kanalı kapandıysa istemciden bağlantıyı yeniden başlatın.

Araç keşfi servis başına en fazla 10 saniye sürer. Yanıt vermeyen servisler atlanır ve stderr üzerinden bildirilir. Tümü başarısızsa listeleme hata döndürür. Erişim düzeldiğinde araç listesini yenileyin. HTTP 401 sonrasında sonraki çağrı yeni token alır. HTTP 403 için servis izinlerini kontrol edin.

`LINBIK_AGENT_TIMEOUT_MS` araç çağrısının bağlantı dahil süresini sınırlar. Varsayılan 40000 ms, izin verilen aralık 500–300000 ms’dir. Token alımı ayrıca en fazla 15 saniye sürer. Alt süreç tamamen kilitlenirse ana süreç bu sürelerin toplamına 5 saniye ekleyerek alt süreci kapatır. Bu durumda eşzamanlı işlemlerin sonuçları da belirsizdir. İstemcinin zaman aşımını buna göre ayarlayın.

Kaynak testleri için `npm test` çalıştırın. Testler yerel sahte sunucularla çalışır ve gerçek anahtar gerektirmez.

## API sözleşmesi

`POST /api/agent/tokens` isteği, `Authorization: Bearer <agent-api-key>` başlığını kullanır. Yanıttaki `data.services[]` öğeleri `serviceId`, `name`, `baseUrl`, `mcpUrl`, `description`, `scopes`, `accessToken` ve `expiresAt` alanlarını içerir. İsteğe `?serviceId=<id>` eklenerek tek servisin token’ı alınabilir.

Servis `Authorization: Bearer <access-token>` alır ve PASETO v4.public imzasını yerel olarak doğrular. Token hedefi tam MCP URL’sidir. `token_type=agent` akışı belirtir. `sub` seçilen profilin kimliğini taşır ve SDK bu değeri `UserId` olarak sunar. `agent_connection_id` kullanılan bağlantının kimliğidir. SDK bu değeri `AsAgent.AgentConnectionId` olarak sunar. Servis düzeyinde erişim için `agent_access=service`, işlem bazlı erişim için `scope` gönderilir. Servisin izin modu değişirse bağlantının yeniden kaydedilmesi gerekir. Anahtar veya izin iptali yeni token üretimine hemen yansır. Önceden üretilen token’ların ömrü beş dakikadır. MCP adresi değiştiğinde kullanıcı ilgili bağlantının izinlerini tekrar kaydetmelidir.
