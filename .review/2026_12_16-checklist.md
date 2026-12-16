# 2026-12-16 — проход по чек-листу «50 пунктов перед релизом»

Только чтение. Номера строк на 2026-12-16. Каждая находка — отдельная сессия починки: раздел самодостаточен.
Метки: **[стенд]** — воспроизведено на MetaAppStand; **[код]** — строка прочитана глазами; **[аудит]** — найдено
подагентом, строку не перепроверял — сначала открыть и убедиться.
Не повторяет `.review/2026_10_10*` (там уже: ручной antiforgery на account-страницах — `06-identity-web-misc.md:31`).

## Находки

### ~~1. Отражённая XSS: сегмент URL вставляется в скрипт страницы сырым — [стенд]~~
**Закрыто 2026-12-16** (`6b6b9336`): `VueDataScripter.ReplaceFooter` — один футер для Vue 2 и Vue 3; `BaseUrl` как
JS-литерал (`JsonConvert.ToString`, `EscapeHtml`), в `sourceURL` — URL-кодированный путь; строки `sys` тоже через
литерал. Проба на стенде повторена: `window.__xss` не определён. Тест `Tests/TestServices/PageScriptTests`.
- Путь: последний сегмент пути → `PlatformUrl.Id` (`Platform/A2v10.Services/PlatformUrl.cs:88`) → `BaseUrl` (`:111`)
  → `ModelJson.cs:612` → `PageController.cs:162` → `.Replace("$(BaseUrl)", msi.BaseUrl)` (`VueDataScripter.cs:606`).
- Места вставки: `Platform/A2v10.Platform.Web/Builders/VueDataScripter.cs:110` `vm.__doInit__('$(BaseUrl)')`;
  `:113` `//# sourceURL=a2v10://$(BaseUrl)` (выход переводом строки); `Vue3DataScripter.cs:35` `baseUrl: '$(BaseUrl)'`, `:41`.
- Проба: `http://localhost:5310/catalog/agent/index/x');window.__xss=1;('` → список агентов открывается,
  `window.__xss` определён. `_page/catalog/agent/index/x');alert(1);('` → 200, в ответе
  `__doInit__('catalog/agent/index/x');alert(1);('/');`. Index не читает `@Id` — загрузка не падает до рендера.
- Последствие: ссылка в письме (GET, cookie Lax уходит) → скрипт в сессии пользователя: `_data/save`/`invoke`, чтение
  данных. Cookie не украсть (HttpOnly, `document.cookie` пуст).
- Чинить в подстановке значения в скрипт, не в разборе URL: значение как JS-строка (`JsonConvert.ToString` с
  `StringEscapeHandling.EscapeHtml`) — закрывает все места обоих скриптеров. Тот же шаблон: `VueDataScripter.cs:199`
  `'{val}'` для `sys`-значений — проверить там же.

### 2. Классические отчёты не проверяют roles/permissions — [код]
- `Platform/A2v10.Services/ReportService.cs:21-37`: `GetReportAsync` → handler, без `CheckAccess`.
- Рядом проверяются: view (`DataService.cs:158`), command (`:443`), blob (`DataService.Blobs.cs:39`).
- Не смотрел: report handler metadata-слоя — есть ли проверка там.
- Правило в двух копиях: `DataService.CheckAccess` (`DataService.cs:143`) и `BaseAccess.cs:20`. Починка — сначала
  одна функция, потом её вызов в отчётах (см. 19).

### 3. Ленивая загрузка: `prop` из запроса выбирает процедуру модели — [код]
- `DataService.cs:316` `prop` из query → `:333` `view.LoadLazyProcedure(propertyName.ToPascalCase())` →
  `ModelJson.cs:347` `[{CurrentSchema}].[{cm}.{CheckClientName(propName)}]`.
- Инъекции нет: `CheckClientName` (`ModelJson.cs:37-42`) — только идентификатор, не суффикс платформы.
- Но достижима любая `[schema].[Model.X]`: команда `Document.Apply` → `prop=apply`. View грузится с `write: false`
  (`DataService.cs:325`); `roles` команды не проверяются. Параметры (`@UserId`, `@Id`) совпадают с типичной командой.
- Сколько реально опасно — зависит от именования процедур в приложении. Вопрос к автору: как сервер узнаёт, что
  свойство объявлено ленивым (модель знает `$lazy`, сервер на этом шаге — нет).

### ~~4. `$sanitize` вырезает только `<script>` и `<iframe>` — [код] функция, [аудит] места~~
**Закрыто 2026-12-16** (`18d5ec9a`): белый список на `DOMParser` в исходнике `A2v10_Net48` `app/services/utils.js`,
восемь бандлов сверены. Список диалога (`dialog.list`) был `v-text` и не затронут. В приложении (диалог, `<Html>`)
не проверено — только функция на наборе случаев.
- `Web/A2v10.Core.Web.Site/wwwroot/scripts/main.js:928-931`; `<img onerror>`, `<svg onload>` проходят.
- Потребители: `$alert` с `UI:`-сообщением → `v-html="messageText()"` (`main.js:10506`, вызов `:14556`, `:15231`);
  XAML `<Html Content="{Bind}">` → `v-html="$sanitize(...)"` (`Html.cs:25`).
- Последствие: `RAISERROR('UI:…')` с пользовательским текстом или `Html` на пользовательском поле — XSS.
- Исходник `main.js` — в `A2v10_Net48` (8 копий в Core; см. память client-js-sources-net48).

### ~~5. `_static_image` отдаёт исходники приложения залогиненному — [код]~~
**Закрыто 2026-12-16** (коммит `dcf8029d`): `ImageController.StaticImage` отдаёт только MIME `image/*` по `MimeTypes`,
остальное — как отсутствующий файл. Не собрано, не проверено на стенде. Вопрос про `file/{*pathInfo}` ниже открыт.
- `ImageController.cs:125` `pathInfo.Replace('-', '.')` → `_appCodeProvider.FileStreamRO` — любой файл под корнем
  приложения: `_static_image/catalog/agent/model-json`, `.sql`, шаблоны. Корневая защита
  (`InternalAppCodeProviderFile.cs:26-29`) держит только выход из папки приложения.
- Вопрос [аудит]: `file/{*pathInfo}` (`FileController.cs:184-188`) от корня `_files/` — проходит ли `..\` на Windows.

### ~~6. Logout не инвалидирует сессию — [аудит]~~
**Снято 2026-12-16**, оба пункта оставлены как есть; строки перепроверены по коду.
- GET на `Logout`/`Logoff`: последствие — только принудительный выход. Сама платформа выходит POST-ом (`main.js`
  форма на `/account/logoff`; `tabbed.js`, `tabbedsp.js`, Vue 3 shell, `appheader.js` — `/account/logout2`), но
  GET-ссылки в приложениях отсюда не видны, и убирать `[HttpGet]` не стали.
- Скопированная cookie живёт после выхода: украсть её можно только через XSS (cookie `HttpOnly`) или доступ к машине.
  `UpdateSecurityStampAsync` при выходе означал бы «выйти на всех устройствах» (с задержкой до проверки раз в 5 минут);
  убить одну сессию можно только через `ITicketStore`. Если понадобится — отдельная кнопка, а не поведение выхода.
- `AccountController.cs:511-515` `DoLogout` — только удаление cookie, security stamp не меняется.
- Cookie 20 дней, sliding (`Identity.Core/ServicesExtensions.cs:104-105`) → скопированная cookie живёт.
- Logout принимает GET (`AccountController.cs:517-518`) — выход по картинке с чужой страницы.

### 7. Текст исключения уходит клиенту в production — [код]
- `BaseController.cs:91-101` `WriteExceptionStatus` → `ex.Message` без ветки `IsDebugConfiguration`; тело и заголовок
  `Error-Message` (`WebActionResult.cs:128`). `WriteHtmlException` (`:76`) ветку имеет. Так же `JsonResponse.cs:20`.
- Для `UI:`-сообщений это канал по замыслу; цена — системный `SqlException` (имена объектов, текст) идёт тем же путём.
  Развилка: пропускать в prod только `UI:`, остальное — общая фраза + запись в лог.
- **Отложено 2026-12-16.** Перепроверено по коду; одна функция на семь контроллеров. Препятствие: исключения запросов
  не логируются нигде — `ProfileException` (`BaseController.cs:59-62`) пишет только в профайлер, `LogError` в
  платформе есть лишь у фоновых задач и лицензий. Скрыть текст без лога — потерять ошибку совсем. Порядок, когда
  дойдёт: сначала `ILogger` целиком со стеком в `WriteExceptionStatus`, потом общая фраза (лучше с номером записи
  лога) для всего, что не `UI:`. Решение эксплуатации: поддержка идёт в лог, а не в скриншот.

### ~~8. Нет rate limiting — [аудит]~~
**Закрыто 2026-12-16** (коммит `dcf8029d`), перепроверено по коду.
- `ForgotPassword`: одно письмо на аккаунт в минуту (`AccountController.ResetMailAllowed`, статический
  `ConcurrentDictionary` с очисткой на каждом запросе); лишний запрос получает тот же `Success`, чтобы два запроса
  не выдавали, что аккаунт существует. Не проверено на стенде.
- `AddRateLimiter` не делаем: работает внутри приложения, поэтому от DDoS не спасает — запрос нужно принять, чтобы
  отклонить; ключ по IP зависит от хостинга (IIS in-process — клиент; Azure Front Door/App Gateway — прокси) и бьёт
  по офисам за одним NAT. Торможение по IP — на хостинге: IIS Dynamic IP Restrictions, WAF.
- Поправка: `/oauth/register` ничего не пишет в базу (`client_id` — зашифрованная регистрация), код одноразовый,
  refresh ротируется — лимит им не нужен.
- Нигде нет `AddRateLimiter`. Логин — только блокировка аккаунта (5 попыток): перебор одного пароля по многим
  аккаунтам не тормозится. `ForgotPassword` шлёт письма без ограничения (`AccountController.cs:358-389`).
  `/oauth/register`, `/oauth/token` — без ограничения.

### ~~9. CSRF на `_data/*` держится только на SameSite=Lax — [аудит]~~
**Закрыто 2026-12-16** (коммит `dcf8029d`). `[XhrOnly]` на `DataController` (`Filters/XhrOnlyAttribute.cs`): без
`X-Requested-With: XMLHttpRequest` → 400. Свой заголовок делает `fetch` с другого origin preflight-ным, CORS нет;
форма его не ставит. Оба клиента его уже слали (Vue 2 `doRequest`/`upload`, Vue 3 то же) — не хватало проверки.
Стенд: клиентский Reload 200; без заголовка и с чужим значением 400; с заголовком 200. Остаток (`DarkMode`, `Logout`,
`/license` POST ставит только куку `SkipLicense`) — безвреден, Logout решён в п.6.
- Antiforgery на `_data/*` нет; тело читается при любом Content-Type (`HttpHelpers.cs:15-27`) → простой form-POST.
- Lax не защищает от соседнего поддомена (same-site). Без antiforgery: `DarkMode`, `Logout`/`Logout2`, `/license`.

### ~~10. Метаданные выполняют DDL во время запроса → логин только с правами владельца — [аудит]~~
**Снято 2026-12-16.** На запросе DDL выполняется только при расхождении хэша (`SqlDbGenerator.cs:131-137`); при
совпадении — одно чтение `GetDbHash`. В prod схема собрана и выложена вместе с DLL, хэш совпадает, деплой не
запускается; логин без DDL работает, если `a2 meta deploy` выполнен заранее. Останавливает именно хэш, а не режим:
DLL с новой схемой без обновлённой базы попробует DDL и упадёт с отказом базы в правах — громко.
- Не сделано, по решению эксплуатации: скрипта минимальных прав для логина приложения нет (DML на схемы данных,
  execute на `a2meta`/`a2security`) — касается и классических приложений.
- `AppMetadataBuilder.cs:46` `CheckDeployAsync` → `SqlDbGenerator.cs:879-880` create/alter на источнике запроса.
- Гранты в скриптах только `grant execute on schema ::a2sys to public` (`a2v10_platform.sql:27-29`).
- Последствие: минимальные права невозможны; любая будущая инъекция получает DDL. Вопрос: нужен ли deploy на запросе,
  или он должен быть шагом `a2 meta deploy` под отдельным логином.

### 11. JWT и API-ключи — [аудит]
- **Отложено 2026-12-16**, в коде ничего не меняли.
  - `EncodedClaims` и `SkipCheckUser` — это P1.5 из `2026_10_10_fix.md`, отложено 2026-10-11. Хэш вместо ключа
    в открытом виде — та же миграция «все выданные ключи», решать вместе с P1.5.
  - Сравнение через SQL `=` идёт поиском по индексу, атаки по времени нет.
  - `AllowIP` выбирается и нигде не проверяется — вопрос автору: проверять в обработчике или убрать.
  - Refresh token: в Core его никто не хранит и не принимает; `BuildToken` и `ExtractPrincipalFromToken`
    в репозитории не вызываются — мёртвая половина, не дыра. Вопрос автору, нужен ли.
  - JWT issuer/audience важны только при общем ключе подписи; проверять, когда заданы, — правка
    в опубликованном `A2v10.Identity.Jwt`, только по решению автора. Длину ключа 16 символов сверить
    с версией IdentityModel: новые сами отказывают ключу короче 256 бит.
- JWT: `ValidateIssuer`/`ValidateAudience` = false (`JwtBearerSettings.cs:81-82`); минимум ключа 16 символов (`:38`),
  для HS256 нужно 32 байта.
- Вопрос: refresh token (`JwtBearerService.cs:63`) нигде не хранится и не проверяется — задумано?
- API-ключ: в БД открытым текстом, сравнение SQL `=` (`a2v10_platform.sql:519`); `AllowIP` выбирается (`:517`), в C#
  не используется.
- `EncodedClaims`: AES-CBC с IV из конфигурации, без MAC (признано в `ApiKeyAuthenticationHandler.cs:64-67`);
  с `SkipCheckUser` ключ не отозвать.

### ~~12. SignalR-хаб анонимный — [аудит]~~
**Закрыто 2026-12-16** (коммит `dcf8029d`). `[Authorize]` на `DefaultHub`: к хабу подключается только оболочка после
входа (`tabbed.js`, `tabbedsp.js`, Vue 3 `a2v10-core.js`). Стенд: оболочка `negotiate` 200, без куки 401.
- Открыто, вопрос автору: `Clients.All` (`UserId == -1`) — все соединения приложения, при мультитенантном хостинге
  все тенанты. Закрыли бы группы по тенанту; не делалось, пока неизвестно, шлёт ли кто-то `-1` в мультитенантном
  приложении.
- `DefaultHub.cs:13` без `[Authorize]`, `MapHub` без `RequireAuthorization` (`Platform/ServicesExtensions.cs:148`);
  `Clients.All` (`DefaultHub.cs:26,36`) доходит до неаутентифицированных соединений.

### ~~13. `PageSize`/`Offset` без границ; LIKE без экранирования — [аудит]~~
**Закрыто 2026-12-16** (не закоммичено), частично, по решению автора.
- Нижние границы: `PageSize < 1` → по умолчанию, `Offset < 0` → 0 (`SqlBuilderIndex.cs:67-73`). Одно место —
  его читают и экран, и REST API, и MCP (через строку запроса индекса).
- Верхняя граница `PageSize` — не трогаем пока: сначала проверить, не просит ли клиент «всё» для экспорта или печати.
- LIKE без экранирования — **решено оставить**: пользователи ищут с `%` и `_` намеренно, это возможность, а не дыра.
  Права не затрагиваются — поиск внутри видимого.
- `SqlBuilderIndex.cs:71` `Int32.TryParse` без clamp → `:323` `fetch next @PageSize rows only`: `Int32.MaxValue` —
  вся таблица, `0`/отрицательное — SQL-ошибка. То же в API/MCP (`EndpointDataService.cs:196-197`).
- `SqlBuilderIndex.cs:214`, `SqlBuilderFetch.cs:30,181,200`: `N'%' + @Fragment + N'%'` в `nvarchar(255)` —
  `%`/`_`/`[` работают как шаблон; длиннее 253 символов — хвостовой `%` теряется.

### ~~14. Перечисление аккаунтов — [аудит]~~
**Закрыто 2026-12-16** (не закоммичено), частично.
- `TwoFactor` GET: деталь пункта неверна — не бросал (`AppUserStore.FindByNameAsync` отдаёт пустого пользователя,
  `?? throw` мёртв), но `init.login` страницы был именем известного аккаунта и `''` неизвестного. Теперь пользователь —
  из куки второго шага (`GetTwoFactorAuthenticationUserAsync`) и сверяется с логином из URL, как в POST (`eb1386ca`);
  нет куки или другой пользователь — один ответ, редирект на вход. Стенд: без куки известный и неизвестный логин —
  одинаково `/account/login`. Путь с настоящим 2FA не проверен — на стенде нет пользователя с 2FA.
- `EmailNotConfirmed` до пароля — оставлено: выдаёт только неподтверждённые аккаунты, а перестановка при
  `RequireConfirmedEmail = true` требует ручной проверки пароля со счётчиком блокировки.
- Принято как стандарт ASP.NET: `LockedOut` после 5 попыток, `NotAllowed` в `ForgotPassword`, «логин занят» при регистрации.
- `AccountController.cs:214-218` `EmailNotConfirmed` отвечается до проверки пароля; `TwoFactor` GET бросает
  «User not found» (`:910-911`).

### ~~15. Нет X-Frame-Options / CSP — [аудит]~~
**Снято 2026-12-16.**
- Clickjacking с другого сайта уже закрыт `SameSite=Lax`: кука не уходит в `iframe` с чужого сайта, во фрейме
  открывается страница входа. На страницах входа `X-Frame-Options: SAMEORIGIN` ставит сам antiforgery
  (`GetAndStoreTokens`). Остаётся только соседний поддомен — тот же узкий случай, что в п.9.
- CSP не нужен: скрипты страниц инлайн, шаблоны Vue компилируются в браузере — `script-src` потребовал бы
  `'unsafe-inline' 'unsafe-eval'` и ничего бы не закрыл.
- `nosniff` нужен на чужом контенте; он есть на blob, file и image.
- `nosniff` только на ответах blob/file/image. HSTS и редирект на HTTPS есть (`Platform/ServicesExtensions.cs:124-128`).

### ~~16. Легаси `_file`/`_image` POST без allowlist; нет лимита размера запроса — [аудит]~~
**Снято 2026-12-16.** Тип от клиента хранится как есть, но отдача безопасна: `nosniff`, а не показываемое
inline уходит `attachment` (`FileController.cs:49-60`, `ImageController.cs:51-53`). Лимит размера — дефолт
Kestrel/IIS ~30 МБ, для легаси разумно; у новых blob-ов свой `maxSize` на двери.
- `FileController.cs:102`, `ImageController.cs:78` сохраняют `ContentType` клиента как есть; лимиты — на совести
  процедуры. Отдача безопасна (nosniff, SVG — download).
- `MaxRequestBodySize`/`FormOptions`/`RequestSizeLimit` нигде нет → дефолт Kestrel/IIS ~30 МБ.

### ~~17. `ConfirmCode.cshtml` — email через `Html.Raw` — [аудит], низкая~~
**Закрыто 2026-12-16** (не закоммичено). Серьёзнее, чем «низкая»: формат email сервер не проверяет, токен выдан
самому регистрирующемуся, и ссылку можно отправить жертве — скрипт на нашем origin зовёт `_data/*` от её имени.
Плюс `<p>` внутри `#app`: Vue компилирует `{{ }}` даже после HTML-кодирования. Оба views (Vue 2, несмотря на
заморозку, и Vue 3): email через `HtmlEncoder`, `<p v-pre>`. Собирается; на стенде не проверено — нужна регистрация.
- `ConfirmCode.cshtml:12` (и `.vue3.cshtml:12`) `Html.Raw(... Replace("{0}", Model.Email))`. Email из защищённого
  токена (`AccountController.cs:606`), но это текст, введённый при регистрации, на анонимной странице.

### ~~18. `A2v10.ApiHost` — если где-то развёрнут — [аудит]~~
**Снято 2026-12-16.** Решено раньше (P1.5 в `2026_10_10_fix.md`, 2026-10-11): заглушка для проверки подъёма хоста,
нигде не развёрнута. Проект `Sdk.Web`, не пакет; `Tests/` на него не ссылаются. Опасное в нём — только на
развёрнутом хосте.
- `/api/generatekey` `[AllowAnonymous]` (`A2v10.ApiHost/Controllers/ApiController.cs:73-87`) выдаёт ключ для user 99;
  ключ проходит — `SkipCheckUser = true` (`Startup.cs:125-126`). `AgentController`/`WaybillController` без
  `[Authorize]`, fallback-политики нет. `UseDeveloperExceptionPage` во всех окружениях (`Startup.cs:133-136`).
- Похоже на пример. Решение: пометить как sample или закрыть.

### 19. Проверка ролей в двух копиях — [код]
- `DataService.cs:143` `CheckAccess` и `BaseAccess.cs:20` `root.CheckRoles(...)`. Пропуск в отчётах (2) — следствие:
  правило не в одном месте. Чинить вместе с 2.
- **Поправка 2026-12-16:** причинность неверна. `ReportService` просто не вызывает проверку; починка п.2 —
  `DataService.CheckAccess(_currentUser, rep, write: false)` после `GetReportAsync` (`IModelReport : IModelBase`).
  `BaseAccess` — не копия, а другое правило: роли корня base, без permissions и read-only; свести его к `CheckAccess`
  — изменение поведения, отдельный вопрос.

## Вопросы (не проследил до конца)
- `A2v10.Data` (вне репозитория): привязка параметров по имени — регистр? `ModelJson.cs:452-453` кладёт query, потом
  `UserId`; ключ `userid` в query лежит рядом с `UserId` в ExpandoObject. Кто побеждает при case-insensitive сопоставлении?
- `ISqlQueryTextProvider.GetSqlText(key, prms)` (`DataService.cs:216`) получает параметры запроса — приглашение
  склеить их в текст. Реализаций в репозитории нет (тестовая возвращает фиксированный текст).
- Редактор комментариев: `href` из хука `ImageUrl` без проверки схемы (`texteditor.js:104-106`) — `javascript:` из хука
  даст кликабельный скрипт.
- Save не проверяет данные на сервере (`DataService.cs:379-435`): типы — в `A2v10.Data.SaveModelAsync`, required —
  только клиентские валидаторы. Так задумано?

## В порядке (не трогать)
- Identity: стандартный `PasswordHasher`, блокировка 5 попыток, 2FA, security stamp раз в 5 минут.
- SQL: сортировка по `SortColumns` из метаданных, `Dir` — asc/desc, фильтры по колонкам метаданных, значения —
  типизированные параметры, TVP Save из колонок таблицы, `prop` удаления через `CheckClientName`.
- JSON в странице — `EscapeHtml` (`JsonHelpers.cs:14,25`). Identity-страницы — `JavaScriptEncoder`.
- Файлы: `nosniff` везде, inline только растр и PDF; blob-ы — тип по байтам, `accept`, `MaxSize`, ключ GUID, токен на Save.
- Редактор комментариев экранирует всё (`texteditor.js:10-35,79-118`).
- MCP OAuth: PKCE S256, точный redirect URI, одноразовый code, ротация refresh с убийством семьи.
- HSTS, HTTPS-редирект; CORS не настроен (верно для одного origin).

## Не про платформу
Платежи, вебхуки, SEO, политика конфиденциальности и ToS, удаление аккаунта, бэкапы, мониторинг, staging, откат, DR,
секреты и переменные окружения, CI/CD и сканирование зависимостей — решения приложения или эксплуатации.
Тесты: ~480 unit/integration (`Tests/TestsMetadata` 415, `Tests/TestServices` 62); e2e, нагрузочных и тестов
безопасности нет.
