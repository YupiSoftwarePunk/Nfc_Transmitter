# Contributing to OpenShare-Bridge

Будем рады любым Pull Request, баг-репортам и идеям!

## Локальный запуск

- **Сервер (`.NET 9`):**
  ```powershell
  dotnet run --project server/server.csproj --no-launch-profile
  ```
- **Клиент (`Android / Kotlin`):**
  Откройте папку `client/` в Android Studio или соберите APK из терминала:
  ```powershell
  cd client
  .\gradlew.bat assembleDebug
  ```

## С чего начать

Посмотрите актуальные задачи в [ROADMAP.md](./ROADMAP.md) (например, системный трей для Linux/macOS, передача файлов или веб-клиент / PWA для iOS) или откройте Issue с вашим предложением.