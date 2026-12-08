# Сборка Mini Portable для GitHub

Mini Portable собирается из зафиксированного коммита с помощью [сборщика](../../tools/build-portable-components-release.ps1). Публичные версии используют лимит **500 МБ** как для ZIP, так и для распакованного стартового комплекта. Пакеты, которые пользователь устанавливает позже, учитываются отдельно.

## GitHub Actions

После обновления исходников откройте **Actions → Build Mini Portable → Run workflow**, выберите ветку и укажите имя файла без расширения. Для текущих изменений выбирайте `main`. Для сборки другого тега выполните локальный сценарий из его рабочего дерева. Сборка запускается на Windows и использует тот же PowerShell-сценарий, что и локальная сборка.

В разделе **Artifacts** успешного запуска появится комплект из трёх файлов:

| Файл | Назначение |
| --- | --- |
| ZIP с указанным именем | Готовый архив для GitHub Releases. Он лежит внутри скачанного артефакта Actions. |
| SHA256SUMS.txt | Контрольная сумма именно внутреннего ZIP. |
| mini-portable-build.json | Исходный коммит, версия .NET SDK, хеш каталога компонентов, размеры и SHA‑256 ZIP. |

Публикация выполняется отдельно в **GitHub Releases**. Привяжите релиз к тегу, который указывает на `sourceCommit` из манифеста, и приложите три проверенных файла. Проверка полного развёртывания на чистой Windows и приёмка релиза отслеживаются в [#30](https://github.com/Dementius-cell/Game-Translator/issues/30).

## Локальная сборка и проверка

Запустите из корня репозитория в PowerShell 7 на Windows x64 с .NET SDK 9 и доступом к источникам пакетов:

```powershell
./tools/build-portable-components-release.ps1 -ReleaseName GameTranslator-Mini-Portable-win-x64 -RequireCleanSource
./tools/build-portable-components-release.ps1 -ReleaseName GameTranslator-Mini-Portable-win-x64 -RequireCleanSource -VerifyOnly
```

Выходные файлы создаются в игнорируемом Git каталоге `artifacts/releases/portable` под именем сборки. Для повтора с сохранением прежнего результата задайте новое имя. Можно передать `-BootstrapSourceDirectory` с уже скачанными компонентами. Сценарий использует каждый из них только при совпадении размера и SHA‑256.

Параметр `-RequireCleanSource` проверяет зафиксированное состояние отслеживаемых файлов. Для проверки готового набора в другом месте передайте его родительскую папку через `-ReleaseRoot` и используйте исходный коммит, указанный в манифесте.

## Структура ZIP

```text
GameTranslator/
  GameTranslator.UI.exe
  GameTranslator.UI.runtimeconfig.json
  portable-components.enabled
  START-HERE.txt
  COMPONENTS.txt
  Apache-2.0.txt
  candidate-detector/
    paddle_text_detector_worker.py
  ocr-bootstrap/
    python-3.12.10-embed-amd64.zip
    wheels and detector model from the pinned catalog
  x64/
    leptonica-1.85.0.dll
    tesseract55.dll
  licenses/dotnet/
  .NET Desktop, SQLite and application dependencies
```

Стартовые файлы OCR выбираются из [каталога компонентов](../../src/GameTranslator.Infrastructure/Ocr/portable-gpu-artifacts.json). Набор включает встроенный Python, модель детектора и зависимости размером менее 100 МБ, кроме пакетов NVIDIA. Пакеты NVIDIA, крупные GPU-компоненты и выбранные данные Tesseract приложение при необходимости получает во время настройки. Профили, пользовательские настройки, диагностика и файлы установленного OCR-окружения хранятся вне стартового ZIP.

Сборщик проверяет корень и обязательные файлы архива, точный состав и SHA‑256 стартовых OCR-компонентов, лимиты размера и соответствие архива манифесту. Успешная сборка и проверка ZIP подтверждают состав поставки. Для приёмки установки и OCR остаётся отдельный запуск на целевой Windows.
