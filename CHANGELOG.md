# Changelog

Each version's section becomes its GitHub release notes (`.github/workflows/release.yml`), and Pylon shows it in
"What's new" after updating — the part between `<!-- ru -->` and `<!-- en -->` in Russian, the rest in English.

## 2.3.20

<!-- ru -->
- Стили цвета визуализатора по обложке: вся обложка, яркая, пастель, глубокая, соседние, контраст, главный и второй цвет, белый и чёрный. Выбор в панели визуализации, по умолчанию прежние цвета.
- Аура чуть живее реагирует на звук.

<!-- en -->
- Visualizer color styles from the cover: whole cover, vivid, pastel, deep, neighbors, contrast, main and second color, white and black. Pick one in the visualizer panel; the original colors stay the default.
- Aura reacts to the music a little more.

## 2.3.19

<!-- ru -->
- Тексты по словам: Pylon спрашивает сервис Booppad, который собирает пословные тексты из нескольких источников. Работает рядом со Spicy Lyrics и LRCLIB, отключается в настройках («Тексты»). Отправляются только название, исполнитель, альбом и длина трека.

<!-- en -->
- Word-by-word lyrics: Pylon asks the Booppad service, which gathers word-synced lyrics from several sources. It works alongside Spicy Lyrics and LRCLIB and can be turned off in settings ("Lyrics"). Only the track title, artist, album and length are sent.

## 2.3.18

<!-- ru -->
- «Обновить» в карточке обновления теперь сразу скачивает и перезапускает Pylon, без лишней кнопки «Перезапустить».

<!-- en -->
- "Update" on the update card now downloads and restarts Pylon right away, with no extra "Restart" button.

## 2.3.17

<!-- ru -->
- Кнопка «Перезапустить» в карточке обновления сразу отвечает: показывает «Перезапуск…», окно больше не замирает. Если обновление не запустилось, карточка говорит об этом, а не закрывает Pylon молча.
- Обновления проверяются чаще: раз в 15 минут вместо 6 часов.

<!-- en -->
- The "Restart" button on the update card now responds at once: it shows "Restarting…" and the window no longer freezes. If the update fails to start, the card says so instead of closing Pylon silently.
- Updates are checked more often: every 15 minutes instead of 6 hours.

## 2.3.16

<!-- ru -->
- Новый режим визуализации «Аура»: мягкие слои цветов обложки поверх страницы. В светлой теме без чёрного фона, на паузе спокойная сине-серая палитра.

<!-- en -->
- New visualizer mode "Aura": soft layers of the cover's colors over the page. No black background in the light theme, a calm blue-grey palette on pause.

## 2.3.15

<!-- ru -->
- Трек из библиотеки стартует сразу: окно больше не замирает на полсекунды (видеокарта для визуализации создаётся в фоне, страница библиотеки не перестраивается при смене трека).
- Открытие файла из проводника быстрее: обычные пути больше не идут через лишний переход в фон.

<!-- en -->
- A track from the library starts at once: the window no longer stalls for half a second (the visualizer's GPU device is created in the background, the library page is not rebuilt on a track change).
- Opening a file from Explorer is faster: plain paths no longer take a needless trip to the thread pool.

## 2.3.14

<!-- ru -->
- Исправлено зависание и вылет через минуту воспроизведения с визуализацией (утечка памяти в GPU-визуализации: падало примерно на 4500-м кадре).
- Карточка обновления теперь в углу экрана над треем Windows, показывается только когда есть новая версия; карточки «обновлено до…» больше нет.
- Обновления проверяются автоматически и тогда, когда Pylon свёрнут в трей.

<!-- en -->
- Fixed the freeze and crash after about a minute of playback with the visualizer (a GPU visualizer memory leak: it crashed around frame 4500).
- The update card is now in the screen corner above the Windows tray and appears only when a new version is available; the "updated to…" card is gone.
- Updates are checked automatically even while Pylon sits in the tray.

## 2.3.13

<!-- ru -->
- Обновления: всплывающая карточка справа внизу вместо окна. В ней видны изменения всех пропущенных версий, есть «Пропустить», «Позже», «При выходе»; скачивание идёт в фоне.
- Открытие файла больше не зависает: диск, волна, тексты, палитра обложки и панель библиотеки обрабатываются вне основного потока.
- Плавнее интерфейс: остановка плеера, опрос чужого плеера и микшера, сохранение библиотеки и захват звука не мешают отрисовке.
- Исправлены мелкие гонки: Stop возле плавного перехода, кэш устройств вывода, порядок промежуточного и итогового текста.

<!-- en -->
- Updates: a card in the bottom-right corner instead of a window. It lists the changes of every version you skipped, with Skip, Later and On exit; the download runs in the background.
- Opening a file no longer freezes the player: disk access, the waveform, lyrics, the cover palette and the library panel run off the main thread.
- Smoother interface: stopping the player, polling another player and the mixer, saving the library and audio capture no longer get in the way of drawing.
- Small races fixed: Stop near a crossfade, the output device cache, the order of interim and final lyrics.

## 2.3.12

<!-- ru -->
- Светлая тема: название и текст песни читаются поверх визуализации.

<!-- en -->
- Light theme: the title and the lyrics are readable over the visualizer.

## 2.3.11

<!-- ru -->
- Новая панель «Визуализация…»: настоящие кадры каждого стиля, большое превью, выбор обложки и «Тонкая настройка».
- Стиль Siri переименован в «Сфера».
- Звук другого плеера: «Обложка внутри» работает, «Визуализация…» открывает панель.
- Текст без синхронизации прокручивается сам и доходит до конца вместе с песней.
- Исправлен чёрный экран визуализации при нечётной ширине окна.
- Spicy Lyrics: можно указать свой ключ и проверить его (Настройки → Текст песни); синхронизация сообщества больше не заменяется более простой.
- Исправлены переключатели и меню, которые показывали не то состояние.
- Внешние субтитры не дублируются в меню второй дорожки; значок выхода из полного экрана.
- Запись останавливается при смене трека или Стоп; занятая горячая клавиша снимается со старого действия; «Сбросить всё» не трогает горячие клавиши, Last.fm и первое знакомство.
- Убраны неработающие настройки: режим разработчика, скрытые файлы, источник обложек, свои пропорции и обрезка.

<!-- en -->
- New "Visualization…" panel: a real frame of every style, a large preview, the cover choice and "Fine tuning".
- The Siri style is renamed to "Sphere".
- Other players: "cover inside" works, and "Visualization…" opens the panel.
- Unsynced lyrics scroll by themselves and reach the end with the song.
- Fixed a black visualizer at odd window widths.
- Spicy Lyrics: use your own key and check it (Settings → Lyrics); community sync is no longer replaced by a plainer one.
- Fixed switches and menus that showed the wrong state.
- External subtitles no longer appear twice in the second-track menu; new icon for leaving fullscreen.
- Recording stops on a track change or Stop; a taken hotkey is removed from its old action; "Reset all" keeps hotkeys, Last.fm and onboarding.
- Removed settings that did nothing: developer mode, hidden files, art source, custom aspect and crop.

## 2.3.10

<!-- ru -->
- Визуализация: можно выбрать, где обложка — внутри эффекта или отдельно (Визуализация… → Обложка).
- Анимация на паузе идёт с той же частотой кадров, что и при игре; выбранные 120 кадров действуют и для стилей на видеокарте.
- Правый клик по обложке и по тексту песни открывает одно меню; остальные команды — в «Ещё».
- Убраны два лишних подменю визуализатора: всё настраивается в окне «Визуализация…».
- Убраны стили Рябь, Лучи, Горизонт, Жидкость и Голос; вместо них включается Плазма.

<!-- en -->
- Visualizer: choose whether the cover sits inside the effect or on its own (Visualization… → Cover).
- The animation keeps its frame rate while paused; 120 frames a second now applies to the GPU styles too.
- Right-clicking the cover or the lyrics opens the same menu; the other commands are under "More".
- Two duplicate visualizer submenus are gone: everything is in the "Visualization…" window.
- The Ripple, Radial, Horizon, Liquid and Voice styles are removed; Plasma takes their place.

## 2.3.9

<!-- ru -->
- Визуализация переписана с нуля на видеокарте: Плазма (по умолчанию), Siri, Облако, Вайб и Лучи света. Цвета берутся из обложки, реакция плавная: бас, удары, темп, голос. Прежние шейдерные сцены заменены на Плазму.
- Интернет-радио: ссылки https идут через системный прокси (раньше некоторые станции молчали); если звука нет, плеер об этом пишет.
- Интернет-радио: название станции вместо куска ссылки, без поиска текста для прямого эфира, пустая обложка не закрывает визуализацию.
- Главное меню не наезжает на левую панель; угол сцены прямой, пока панель выезжает.

<!-- en -->
- The visualizer is rewritten on the GPU: Plasma (default), Siri, Cloud, Vibe and Light Rays. Colors come from the cover, the motion follows bass, hits, tempo and voice. The previous shader scenes become Plasma.
- Internet radio: https addresses go through the system proxy (some stations stayed silent before); the player says so when no sound arrives.
- Internet radio: the station's name instead of a piece of its address, no lyrics search for live streams, an empty cover no longer hides the visualizer.
- The main menu keeps clear of the left panel; the stage corner is square while the panel slides.

## 2.3.8

<!-- ru -->
- Главное меню больше не прилегает вплотную к левой панели.
- Визуализация за обложкой: оставлены Мягкое сияние, Кольца, Орб, Лучи света, Нити и новый Кристалл; убраны Орбиты, Корона и остальные шейдерные сцены. Выбранные убранные стили заменяются на Био.
- Визуализация слушает не только громкость: тембр, темп и удары, настроение, баланс низов и верха, тональность; громкость трека не меняет вид.

<!-- en -->
- The main menu no longer sits flush against the left panel.
- Visualizer behind the cover: kept Soft Aurora, Rings, Orb, Light Rays, Strands and the new Crystal ball; removed Orbits, Crown and the other shader scenes. A removed style that was selected becomes Bio.
- The visualizer listens to more than loudness: timbre, tempo and beats, mood, bass/treble balance and tonality; the track volume does not change how it looks.

## 2.3.7

<!-- ru -->
- Визуализация за обложкой: 19 новых шейдерных сцен (Шёлк, Хром, Эфир, Сфера, Дымка, Плазма, Спираль, Частицы, Пучки, Лучи света, Столб, Призма, Нити, Линии, Сетка, Фигуры, Вуаль, новые Сияние и Кольца). Работают на видеокарте, реагируют на бас и удары; ряд «Качество» в панели визуализации.
- Панель визуализации: плитки с живыми превью.
- «Только текст»: выравнивание текста (слева, по центру, справа), нижняя панель открывается от середины нижней половины окна, минимум две строки, «Копировать строку» в меню.
- Громкость Spotify через Web API (нужен Premium); регулировка через микшер Windows — по желанию в настройках.
- Автопроверка обновлений раз в 6 часов; меню у левой панели не прилипает к ней.
- Исправлено: «Что-то пошло не так (AggregateException)» при поиске текста; сайдбар не ломает видео при открытии.

<!-- en -->
- Visualizer behind the cover: 19 new GPU shader scenes (Silk, Chrome, Ether, Orb, Haze, Plasma, Helix, Particles, Beams, Rays, Pillar, Prism, Strands, Lines, Grid, Shapes, Veil, plus new Aurora and Rings). They react to bass and kicks; a Quality row in the visualizer panel.
- Visualizer panel: tiles with live previews.
- Lyrics-only window: text alignment (left, center, right), the bottom bar opens from the middle of the lower half, at least two lines, "Copy line" in the menu.
- Spotify volume through the Web API (Premium required); the Windows mixer route is an opt-in setting.
- Updates are checked every 6 hours; the menu keeps a gap from the left panel.
- Fixed: "Something went wrong (AggregateException)" while searching lyrics; the sidebar no longer disturbs video when opening.

## 2.3.6

<!-- ru -->
- Боковые панели открываются и закрываются без подтормаживаний: сцена больше не перестраивается на каждом кадре.
- Текст: точки паузы и свечение берут цвет обложки, когда текст в цвет обложки; отыгравшая строка уходит плавнее; лёгкое размытие соседних строк во всех стилях (кроме облегчённого режима).

<!-- en -->
- Side panels open and close without stutter: the stage is no longer re-laid out every frame.
- Lyrics: interlude dots and glow follow the cover color when the text does; a finished line fades out more gently; a light blur on neighbouring lines in every style (except light mode).

## 2.3.5

<!-- ru -->
- Тексты находятся чаще и быстрее: Spicy и LRCLIB ищутся одновременно, текст LRCLIB появляется сразу, Spicy ищется до трёх раз и заменяет его. Сбой сети больше не запоминается как «текста нет».
- Строка без пословной синхронизации заливается сверху вниз с мягким краем.
- Окно «Только текст»: можно выключить текст (мини-плеер с громкостью), режим «на строку меньше во время игры», ползунок размытия акрила, плашки под строками в прозрачном режиме, перемотка по полосе прогресса.
- Исправлено: визуализация в окне, открытом из трея; пропадающие кнопки окна; обложка, которая иногда не менялась; кнопки, закрывавшие прогресс в маленьком окне.
- Громкость Spotify — через вход в Spotify (нужен Premium), окно Spotify больше не выскакивает. Громкость через микшер Windows — отдельная настройка, по умолчанию выключена; изменённые громкости возвращаются при выходе.

<!-- en -->
- Lyrics are found more often and faster: Spicy and LRCLIB are searched at once, LRCLIB text shows right away, Spicy is tried up to three times and replaces it. A network failure is no longer remembered as "no lyrics".
- Lines without word timing fill from top to bottom with a soft edge.
- Lyrics-only window: lyrics can be turned off (a mini player with volume), "one line less while playing", an acrylic blur slider, plates under lines in transparent mode, seeking on the progress bar.
- Fixed: the visualizer in a window opened from the tray; window buttons disappearing; the cover sometimes not changing; controls covering the progress bar in a small window.
- Spotify volume goes through signing in to Spotify (Premium required), so Spotify no longer jumps to the front. Volume via the Windows mixer is now a separate setting, off by default; changed volumes are restored on exit.

## 2.3.4

<!-- ru -->
- Текст без синхронизации по словам больше не подсвечивается выдуманно по словам: строка загорается целиком, заливка идёт снизу вверх за время строки.

<!-- en -->
- Lyrics without word timing are no longer lit word by word with made-up timings: the whole line lights up, filling from bottom to top over the line's time.

## 2.3.3

<!-- ru -->
- Текст без слоговой синхронизации теперь тоже в стиле Spicy: заливка по словам, свечение, плавность.
- Исправлено: текст с синхронизацией иногда не прокручивался.
- Текущая строка заметнее: остальные сильнее затемнены и размыты. Слова больше не разрываются по слогам при переносе.
- Вместо «Ищу текст…» — аккуратная анимация загрузки.
- Окно «Только текст»: фон обложки на выбор (градиент, пятна, большая обложка), цвет текста «Цвет обложки», визуализация за текстом, перемешивание, повтор, время и громкость внизу; шапка не ломается в узком окне, «Поверх других окон» совпадает с пином.
- При управлении Spotify и другими плеерами раскладка по центру, как в обычном плеере.

<!-- en -->
- Lyrics without syllable timing now use the Spicy style too: word-by-word fill, glow, smooth motion.
- Fixed: synced lyrics sometimes stopped scrolling.
- The current line stands out more: other lines are dimmer and more blurred. Words no longer break at syllables when wrapping.
- A neat loading animation instead of "Looking for lyrics…".
- Lyrics-only window: cover background styles (gradient, blobs, big cover), "Cover color" text, a visualizer behind the lyrics, shuffle, repeat, time and volume at the bottom; the header holds up in a narrow window, and "Keep window above other windows" matches the pin.
- When controlling Spotify and other players, the layout is centred like the regular player.

## 2.3.2

<!-- ru -->
- Новое главное меню: поиск, плитки «Файл / Папка / Поток / Диск», подменю «Трансляция», «Библиотека», «Справка» — помещается без прокрутки.
- Правый клик по играющему треку (обложка, очередь, видео, Spotify): карточка трека, быстрые действия, сдвиг текста прямо в меню.
- Кнопка «Визуализация»: живые превью стилей за обложкой, полоски под обложкой, яркость, чувствительность, цвета. Шесть новых стилей, среди них «Поток» в духе «Моей волны».
- При управлении Spotify и другими плеерами — та же визуализация, что в Pylon, от звука самого приложения.
- Окно «Только текст»: фон «Обложка», «Акрил» или «Прозрачный», цвет текста подстраивается под то, что под окном, одна панель настроек, скруглённые углы, управление внизу по наведению, пункт в трее. Не замирает при свёрнутом главном окне.
- Плавнее автопрокрутка текста; исправлены непереведённые надписи и мелочи интерфейса.

<!-- en -->
- New main menu: search, File / Folder / Stream / Disc tiles, Cast, Library and Help submenus — fits without scrolling.
- Right-click on what's playing (cover, queue, video, Spotify): a track card, quick actions, lyrics offset right in the menu.
- Visualization button: live previews of the styles behind the cover, bars under the cover, brightness, sensitivity, colours. Six new styles, including Flow in the spirit of Yandex "My Wave".
- When controlling Spotify and other players, the same visualizers as in Pylon, driven by that app's sound.
- Lyrics-only window: Cover, Acrylic or Transparent background, text colour that adapts to what's behind the window, one settings panel, rounded corners, controls at the bottom on hover, a tray item. It no longer freezes while the main window is minimized.
- Smoother lyrics auto-scroll; untranslated labels and small UI issues fixed.

## 2.3.1

<!-- ru -->
- Окно «Только текст»: три вида на выбор (Spicy, «Живой», «Сцена»), прозрачность окна, свои кнопки окна и управление воспроизведением при наведении.
- Текст в плеере и в окне «Только текст» выглядит одинаково: мягкое сглаживание шрифта, сильнее свечение активной строки, перенесённые строки по центру.
- Тексты Spicy находятся чаще: артист на латинице и кириллице считается одним («Eldzhey» = «Элджей»); поиск ждёт длительность трека и не берёт Spotify ID прошлого трека.
- Громкость Spotify меняется ползунком в самом Spotify; если его не найти — как раньше, через микшер.

<!-- en -->
- Lyrics-only window: three looks (Spicy, Live, Stage), window transparency, its own window buttons and playback controls on hover.
- Lyrics look the same in the player and the lyrics-only window: smoother font rendering, stronger glow on the active line, wrapped lines centred.
- Spicy lyrics are found more often: an artist in Latin and Cyrillic script counts as one; the lookup waits for the track length and no longer uses the previous track's Spotify ID.
- Spotify volume now moves Spotify's own slider, falling back to the mixer if the slider isn't found.

## 2.3.0

<!-- ru -->
- Чужой плеер (Spotify, YouTube в браузере): громкость приложения и mute прямо под кнопками управления, визуализатор звука этого приложения.
- Стиль текста прямо над текстом: кнопка открывает выбор стиля, шрифта, цвета и перевода — в музыке, чужом плеере и окне «Только текст».
- Окно «Только текст» открывается кнопкой рядом с текстом; в окне появилась кнопка «поверх всех окон».
- Стиль Spicy ближе к Spicy Lyrics: заливка бежит по слову, свечение долгих слов по буквам, слоги чуть разъезжаются от центра, соседние строки размыты, прокрутка плавнее.
- Исправлено: перенесённая строка текста налезала на следующую; тёмный угол живого фона в очень широких окнах.

<!-- en -->
- Other players (Spotify, YouTube in a browser): the app's volume and mute right under the playback controls, and a visualizer of that app's sound.
- Lyrics style right above the lyrics: a button opens style, font, color and translation — in the music view, other players and the lyrics-only window.
- The lyrics-only window opens with a button next to the lyrics, and has a visible "keep above other windows" pin.
- The Spicy style moves closer to Spicy Lyrics: a fill sweeps across each word, long words glow letter by letter, syllables drift slightly apart from the word's centre, nearby lines are blurred and scrolling is smoother.
- Fixed: a wrapped lyric line overlapping the next one; a dark corner of the live backdrop in very wide windows.
## 2.2.0

<!-- ru -->
- Тексты песен находятся заметно чаще: Spicy Lyrics теперь ищет по названию и артисту, а не только по Spotify ID; названия очищаются от «feat.», «Remastered», скобок; кандидаты сверяются по названию, артисту и длительности. Новый запасной источник — NetEase.
- Текст для Spotify и других плееров больше не сбивается: учитывается скорость, пауза не откатывает строку назад, пауза и перемотка в плеере подхватываются сразу. Сдвиг текста теперь работает и для другого плеера и запоминается для каждого трека.
- Окно «Только текст»: текст из Pylon или любого играющего приложения (авто или на выбор), полный экран по F11, поверх всех окон.
- Микшер в «Управлении другим плеером»: громкость и звук каждого приложения, управление каждым плеером и скоростью, общий пуск/пауза для группы, «Только этот» и пресеты громкостей.

<!-- en -->
- Lyrics are found much more often: Spicy Lyrics now searches by title and artist, not only by Spotify ID; titles are cleaned of "feat.", "Remastered" and brackets; candidates are checked by title, artist and length. NetEase is a new fallback source.
- Lyrics for Spotify and other players stay in sync: playback speed is respected, pausing no longer jumps a line back, and pause and seeking in the player are picked up at once. Lyrics timing can now be shifted for another player too and is remembered per track.
- "Lyrics only" window: lyrics from Pylon or any playing app (automatic or chosen), full screen with F11, always on top.
- Mixer in "Control Another Player": volume and mute per app, transport and speed for each player, group play/pause, "Only this one" and volume presets.

## 2.1.8

<!-- ru -->
- Прогресс для всех долгих операций: полоса, скорость и оставшееся время — модель речи, ffmpeg, библиотеки движка, yt-dlp, офлайн-плейлисты, синхронизация субтитров, конвертация и фоновые задачи.
- В окне приветствия можно сразу включить быстрый видеодвижок (скачает FFmpeg, около 80 МБ).
- Фон «Размытый кадр» под видео нагружает процессор в 4–5 раз меньше; полоса перемотки и таймер в трее тоже стали экономнее.
- Иконки строятся в 8 раз быстрее при запуске; обложки и волна загружаются без подвисаний интерфейса, поиск в библиотеке не пересобирает список на каждую букву.
- Исправлено: анализ звука, синхронизация и субтитры из речи при апострофе в пути временной папки; короткие метки времени VTT при сдвиге; копившиеся соединения в «Смотреть вместе»; обложка прошлого трека в медиа-плашке Windows; зависший ffmpeg при чтении субтитров; сбои при недоступном диске.

<!-- en -->
- Progress for every long operation: a bar, speed and time left for the speech model, ffmpeg, engine libraries, yt-dlp, offline playlists, subtitle sync, conversion and background tasks.
- The welcome window can turn on the fast video engine right away (downloads FFmpeg, about 80 MB).
- The "Blurred frame" backdrop behind video uses 4–5 times less CPU; the seek bar and the tray timer are cheaper too.
- Icons are built 8 times faster at startup; covers and waveforms load without UI stalls, and library search no longer rebuilds the list on every letter.
- Fixed: sound analysis, subtitle sync and speech subtitles with an apostrophe in the temp folder path; short VTT timestamps when shifting; piling connections in Watch Together; the previous track's cover in Windows media controls; a stuck ffmpeg when reading subtitles; crashes on an unavailable drive.
## 2.1.7

<!-- ru -->
- Кнопка отмены открытия больше не сдвигает управление: появляется поверх области воспроизведения только при ожидании дольше 800 мс и исчезает после открытия или отмены.
- Убрана плашка «Открытие медиа…», которая оставалась после начала воспроизведения. Esc отменяет открытие сразу; старые запросы не показывают кнопку для нового файла.

<!-- en -->
- Cancel opening no longer shifts playback controls. It appears over the playback area only after an 800 ms wait and disappears when opening completes or is cancelled.
- Removed the opening notification that lingered after playback started. Esc cancels immediately; stale requests cannot show the cancel button for a newer file.
## 2.1.6

<!-- ru -->
- Запоминание дорожек, скорости и задержек для файла; предпочтения дорожек для папки сериала.
- Отмена изменений очереди, импорт/экспорт плейлистов и перенос путей библиотеки с предпросмотром.
- Поиск действий и настроек, экономия эффектов на батарее, портативный профиль и безопасный запуск.
- Клавиатурное управление громкостью/перемоткой, UI Automation, карточка тракта воспроизведения и изолированные замеры производительности.
- Переделано раскрытие левой панели: подготовка первого открытия, плавное прерывание и закрытие без растягивания изображения.
- Исправлен устаревший таймер буферизации, который мог запускать восстановленный на паузе файл.

<!-- en -->
- Remember per-file tracks, speed and delays, with explicit folder-level series track preferences.
- Undo queue changes, import/export playlists, and preview library path relinking.
- Search actions and settings; battery effect savings, portable profiles and safe startup.
- Keyboard and UI Automation support for volume/seeking, playback pipeline diagnostics and isolated performance probes.
- Reworked sidebar opening, first-use preparation, interruption and closing without stretching the picture.
- Fixed a stale prebuffer timer resuming a file restored in a paused state.
## 2.1.5

<!-- ru -->
- Большие очереди используют меньше памяти: удалены копии всей очереди для каждой строки, контекстные меню создаются при открытии.
- Поиск по исполнителям, альбомам и жанрам использует подготовленные группы без проверки каждого файла при вводе. Добавленные во время сканирования папки индексируются повторным проходом; миниатюры обновляются после изменения тегов.
- Исправлены гонки видеопревью, устаревших запросов текстов, повторяющиеся субтитры и восстановление данных для путей с другим регистром букв.
- Ограничены параллельные запросы текстов и проксирования, добавлена отмена ненужной работы. Загрузки инструментов имеют тайм-аут бездействия и отмену; история фоновых задач освобождается после завершения.
- Собственный движок ограничивает буфер пакетов, освобождает кадр при ошибке показа и обновляет последнюю картинку при изменении размера после конца файла.
- Боковые панели пересчитывают ширину один раз за переход. Убраны анимации размытия далёких строк, таймер прогресса останавливается в трее и паузе, нажатие кнопок стало мягче.

<!-- en -->
- Large queues use less memory: removed per-row queue copies and create context menus only when opened.
- Artist, album and genre searches reuse prepared groups without checking every file while typing. Folder additions during indexing trigger another pass; changed metadata invalidates thumbnails.
- Fixed preview-player races, stale lyrics requests, repeated subtitle cues, and restored state for differently cased Windows paths.
- Bounded lyrics and proxy concurrency with cancellation of obsolete work. Tool downloads support cancellation and inactivity timeouts; completed background history releases retained work.
- The optional engine bounds packet buffering, frees frames on presentation failures, and redraws the final picture after resizing.
- Side panels resize once per transition. Distant lyric blur no longer runs springs, the progress timer stops while hidden or paused, and button presses are subtler.

## 2.1.4

<!-- ru -->
- Плавное обратимое включение и выключение текста песни, переход обложки к новой раскладке, короткие переходы мини-текста и вкладок пульта. Панели и меню реагируют быстрее; настройки Windows и клавиатурное управление учитываются.
- Локальные треки сопоставляются по точному исполнителю, длительности и ISRC; исправлен поиск после изменения тегов и лишние перестройки индекса во время импорта.
- Три резервные копии настроек и библиотеки с предложением восстановления. Очередь и позиция сохраняются между запусками без автоматического воспроизведения.
- Фоновые загрузки и конвертации: список задач, отмена, повтор оставшихся элементов, переход к результату. Окно конвертации можно закрыть, оставив работу в фоне.
- При смене или отключении аудиовыхода плеер предлагает выбрать устройство, сохраняя громкость и позицию. Скрытый плеер не открывает диалог поверх других приложений.
- Сохраняется mute при пересоздании движка. Отдельные тестовые профили не меняют общую регистрацию и автозапуск Pylon.
- Разные параметры частей автоматически приводятся к общему формату при склейке с кодированием. Исправлен заголовок длительности объединённого FLAC.
- Офлайн-загрузки различают источники даже при одинаковых названиях файлов.
- Исправлены запоздавшие события и отмена открытия собственного движка. HDR и неподдерживаемое усиление передаются libVLC; таймер сна затухает на обоих выходах.
- Склейка использует выбранный пресет. Конвертация сохраняет результат через временный файл без перезаписи существующих данных. Исправлено время обрезки после 24 часов.
- Безопасный запуск при повреждённом или недоступном профиле с выбором другой папки.
- Предпросмотр отчёта о проблеме, расширенная диагностика и очистка личных данных.
- Отмена открытия медиа кнопкой и Esc; предупреждения о недекодируемых дорожках.
- Более точные причины неудачи поиска текстов и распознавания; повтор и ручной поиск текстов.

<!-- en -->
- Reversible lyrics show/hide transitions, cover layout transitions, and short mini-lyrics and remote-tab transitions. Panels and menus respond faster, respecting Windows animation settings and keyboard input.
- Local recordings match exact artists, duration and ISRC; fixed stale lookups after retagging and repeated index rebuilding during imports.
- Three settings/library backups with recovery offers. Queue selection and position survive restarts without automatic playback.
- Background downloads and conversions with cancellation, retries of remaining items, and output access. Conversion continues after its window is closed.
- Changed or disconnected audio outputs offer a device choice while preserving volume and position. Hidden players defer the dialog instead of interrupting another application.
- Mute survives engine recreation. Isolated test profiles no longer change Pylon's shared shell registration or autostart.
- Joining with an encoding preset normalizes incompatible part parameters. Fixed the combined FLAC duration header.
- Offline downloads distinguish sources even when their filenames match.
- Fixed stale own-engine events and cancelled openings. HDR and unsupported amplification use libVLC; sleep fades affect both outputs.
- Joining follows the selected preset. Conversion commits temporary output without overwriting existing data. Fixed trim times beyond 24 hours.
- Safe startup for unreadable or damaged profiles, with a choice of another folder.
- Problem report preview, expanded diagnostics, and personal-data redaction.
- Cancel media opening with a button or Esc; warnings for tracks that cannot be decoded.
- More precise lyrics and recognition failures, with retry and manual lyrics search.

## 2.1.3

<!-- ru -->
**Ошибки воспроизведения**
- **Понятнее, почему файл не открывается.** Пустой или недоступный файл, веб-страница вместо музыки, известные ошибки сервера или декодера — Pylon показывает причину, если её удалось определить. Если точная причина неизвестна, он так и пишет.
- **Технические подробности и копирование отчёта.** В окне ошибки доступны сведения о дорожках и кодеках и последние сообщения движка. Полный журнал включать не нужно. Вернуться к отчёту можно через меню → «Последняя ошибка воспроизведения…».

**Исправления**
- **Громкость не скачет при смене её максимума.** Например, переключение максимума со 125% на 300% больше не превращает выбранные 50% в 120%. Для разбора отдельных сообщений о громкости в журнал записывается выбранный уровень при начале воспроизведения.
- **Ассоциации файлов.** Окно показывает, какое приложение открывает каждый формат; добавлен поиск. Выбор Pylon подтверждается в настройках Windows, прежний выбор приложения не удаляется. Исправлены обработка ошибки открытия настроек Windows и удержание старой карточки настроек в памяти.
- **HDR и апскейл.** Исправлено формирование параметров, передаваемых движку: выбранные значения теперь доходят до него корректно.
- **Положение субтитров собственного движка.** Варианты «Выше» и «Значительно выше» теперь учитываются.

<!-- en -->
**Playback errors**
- **Clearer reasons when a file cannot be opened.** Empty or inaccessible files, a web page downloaded instead of music, and known server or decoder errors get an explanation when Pylon can identify the cause. If the exact cause is unknown, it says so.
- **Technical details and a copyable report.** The error dialog includes track and codec information and recent engine messages without requiring the full log. Reopen the report from the menu → "Last playback error…".

**Fixes**
- **Changing the maximum volume keeps the selected level.** Switching the maximum from 125% to 300% no longer turns a selected 50% into 120%. The selected level is recorded when playback starts to help investigate separate volume reports.
- **File associations.** The dialog shows which app opens each format and adds search. Choosing Pylon is confirmed in Windows settings, without deleting the previous app choice. Fixed handling of Windows settings launch failures and an event subscription retaining an old settings card.
- **HDR and upscaling.** Fixed the command-line arguments so selected values reach the engine correctly.
- **Own-engine subtitle positioning.** The "Higher" and "Much higher" options are now applied.

## 2.1.2

<!-- ru -->
**Видео и интерфейс**
- **Ctrl + колесо мыши — приближение видео.** Прокрутите вверх, чтобы приблизить, вниз — чтобы отдалить. Обычное колесо работает как раньше.
- **Диагностика интерфейса.** Настройки → Производительность → «Диагностика интерфейса»: режим отрисовки, видеокарта и цветовой режим дисплеев, копирование отчёта и открытие журнала. Если видны чёрные прямоугольники или искажаются цвета, можно попробовать режим совместимости интерфейса.
- **Журнал появляется и без видео.** Сведения об интерфейсе пишутся в errors.log при запуске, в том числе при музыке из другого приложения.

**Тексты и распознавание музыки**
- **Надёжнее поиск Spicy Lyrics:** варианты названия и составного исполнителя, перебор версий трека, поддержка обычных текстов без таймингов. Старые отрицательные результаты больше не мешают повторному поиску, а ошибки сервиса не сохраняются как «текст не найден». При сбое остаётся запасной поиск LRCLIB.
- **Распознавание:** исправлены обработка отпечатка и тайм-ауты. Ошибка загрузки обложки больше не теряет уже найденную песню. Результат по-прежнему зависит от наличия записи в каталоге AcoustID.

**Конвертация и обновления**
- **Используется установленный ffmpeg.** Pylon ищет его в PATH и типовых папках; свой ffmpeg можно выбрать кнопкой в конвертере. Скачивание требуется, только если он не найден.
- **Новые пресеты:** H.264 высокого качества, HEVC, VP9, AV1 и ProRes 422 HQ. Улучшен стандартный H.264, проверяется наличие нужных кодировщиков.
- **Обновлённое предложение обновиться:** версия, список изменений и кнопка «Обновить и перезапустить». Автоматическая проверка при запуске не блокирует интерфейс, окно ждёт закрытия других диалогов.

<!-- en -->
**Video and interface**
- **Ctrl + mouse wheel zooms video.** Scroll up to zoom in and down to zoom out. The ordinary wheel keeps its existing action.
- **Interface diagnostics.** Settings → Performance → "Interface diagnostics" shows the rendering mode, graphics card and display color information, with buttons to copy the report and open the log. Try interface compatibility mode if you see black rectangles or incorrect colors.
- **Diagnostics without video.** Startup information is written to errors.log even when playing music from another app.

**Lyrics and music recognition**
- **More reliable Spicy Lyrics search:** title and collaborator variations, alternate track versions and plain lyrics without timings. Old negative results no longer prevent a fresh search, and service failures are not cached as missing lyrics. LRCLIB remains available as a fallback.
- **Recognition:** improved fingerprint handling and timeouts. An artwork download failure no longer discards a recognized song. Results still depend on AcoustID's catalog.

**Conversion and updates**
- **Uses an existing ffmpeg.** Pylon searches PATH and common installation folders; you can also choose your executable in the converter. A download is needed only when it isn't found.
- **New presets:** high-quality H.264, HEVC, VP9, AV1 and ProRes 422 HQ. The standard H.264 preset is improved, and required encoders are checked.
- **A refreshed update offer:** version, release notes and an "Update and restart" button. Automatic startup checks keep the interface responsive and wait for other dialogs to close.

## 2.1.1

<!-- ru -->
**Новое**
- **Следующий и предыдущий по папке.** Если открыт один файл, кнопки «Следующий» и «Предыдущий» идут по файлам его папки в порядке Проводника.
- **Текст в мини-плеере.** Слова приподнимаются и чуть увеличиваются, пока поются.
- **Плеер по умолчанию в приветствии.** На первом шаге есть кнопка, чтобы сделать Pylon плеером по умолчанию.
- **Офлайн-плейлисты.** Название, исполнитель, альбом и обложка теперь записываются в сам скачанный файл, их видят и другие плееры.

**Исправления**
- **Приветствие.** Выбор темы и цвета не срабатывал.
- **Меню «…»** больше не выходит за окно и листается.
- **Окно обновления** могло открыться дважды.
- **Мини-плеер.** Клик по строке текста иногда перетаскивал окно вместо перемотки.
- **«Текст для Spotify»** открывается одним окном.
- Для отчётов о бледной картинке в errors.log пишутся сведения о видео и видеокарте.

<!-- en -->
**New**
- **Next and previous through the folder.** With one file open, Next and Previous step through the files in its folder, in Explorer's order.
- **Lyrics in the miniplayer.** Words rise and swell a little as they're sung.
- **Default player in the welcome screen.** The first step has a button to make Pylon the default player.
- **Offline playlists.** The title, artist, album and cover are now written into the downloaded file, so other players see them too.

**Fixes**
- **Welcome screen.** Choosing the theme and color didn't work.
- **The "…" menu** no longer goes past the window and scrolls.
- **The update window** could open twice.
- **Miniplayer.** Clicking a lyrics line could drag the window instead of seeking.
- **"Lyrics for Spotify"** opens one window.
- For reports of a pale picture, errors.log now records details about the video and the graphics card.

## 2.1.0

<!-- ru -->
**Собственный видеодвижок (экспериментально)**
- **Видео открывается в несколько раз быстрее.** Новый движок на FFmpeg и Direct3D 11: от команды до картинки около 0,07 секунды вместо 0,35. Включается в Настройки → Воспроизведение → «Собственный видеодвижок Pylon». По умолчанию выключен.
- **Что умеет:** локальные видео, аппаратное декодирование, пауза, перемотка, скорость, громкость, снимок и шаг по кадрам, выбор звуковой дорожки, субтитры SRT и VTT.
- **Всё остальное играет как раньше.** Сеть, музыка, эффекты, главы, субтитры ASS и PGS, 360°, запись и «Смотреть вместе» идут через libVLC, Pylon переключается сам с той же позиции.
- **Нужны библиотеки FFmpeg.** При включении Pylon предложит их скачать: около 80 МБ, на диске около 150 МБ.

**Конвертация**
- **Конвертация переписана на ffmpeg.** Раньше MP4 мог потерять картинку, а время начала клипа не учитывалось. Теперь видео сохраняется в H.264 + AAC, которые играют телефоны и телевизоры, у GIF лучше цвета. Нужен ffmpeg: Pylon предложит скачать его при первой конвертации (около 200 МБ).
- **Обрезка.** В окне конвертации можно обрезать файл: время начала и конца или ползунки на полосе. «Копировать потоки» работает мгновенно, но начинает с ближайшего ключевого кадра; остальные форматы режут точно.
- **Понятные ошибки.** Если в файле нет звука, Pylon так и скажет, а подробности покажет в подсказке. Отмена останавливает ffmpeg и удаляет незаконченный файл.

**Исправления**
- **Превью на полосе перемотки** больше не замирает на файлах с редкими ключевыми кадрами и показывает кадр в пропорциях видео, а не 16:9.

<!-- en -->
**Own video engine (experimental)**
- **Videos open several times faster.** A new engine built on FFmpeg and Direct3D 11 takes about 0.07 seconds from the command to the picture instead of 0.35. Turn it on in Settings → Playback → "Pylon's own video engine". It's off by default.
- **What it does:** local videos, hardware decoding, pause, seeking, speed, volume, snapshots and frame steps, choosing the audio track, SRT and VTT subtitles.
- **Everything else plays as before.** Network, music, effects, chapters, ASS and PGS subtitles, 360°, recording and Watch Together go through libVLC, and Pylon switches by itself from the same position.
- **It needs FFmpeg's libraries.** When you turn it on, Pylon offers to download them: about 80 MB, about 150 MB on disk.

**Conversion**
- **Conversion now runs on ffmpeg.** MP4s could lose their picture before, and a clip's start time was ignored. Video is now saved as H.264 + AAC, which phones and TVs play, and GIFs have better colors. It needs ffmpeg: Pylon offers to download it on the first conversion (about 200 MB).
- **Trimming.** The Convert window can trim a file: type the start and end times or drag the handles on the bar. "Copy streams" is instant but starts at the nearest keyframe; the other formats cut exactly.
- **Clearer errors.** If a file has no sound, Pylon says so, with the details in a tooltip. Cancelling stops ffmpeg and removes the unfinished file.

**Fixes**
- **The seek bar preview** no longer freezes on files with few keyframes and shows the frame in the video's shape instead of 16:9.

## 2.0.4

<!-- ru -->
**Быстрое открытие**
- **Файлы открываются почти мгновенно.** Pylon теперь держится наготове в фоне: крестик прячет окно, а не закрывает плеер, и Pylon запускается вместе с Windows без окна. Двойной клик по видео — окно через 0,2 секунды, картинка через полсекунды (было 1,5–3 секунды). В фоне плеер занимает около 50 МБ памяти.
- **Выйти совсем** — через иконку в трее (она видна, пока окно спрятано). Выключить: Настройки → Общие → «Держать Pylon наготове в фоне».
- **Быстрее и без фона.** Движок воспроизведения загружается одновременно с окном, а связь с Windows (медиаклавиши, громкость) — после первого кадра. Второй файл передаётся уже открытому Pylon втрое быстрее.

<!-- en -->
**Instant opening**
- **Files open almost at once.** Pylon now stays ready in the background: the close button hides the window instead of quitting, and Pylon starts with Windows without a window. Double-click a video and the window is there in 0.2 seconds, the picture in half a second (it used to take 1.5-3 seconds). In the background it takes about 50 MB of memory.
- **To quit for real**, use the tray icon (it shows while the window is hidden). To turn this off: Settings → General → "Keep Pylon ready in the background".
- **Faster without it too.** The playback engine loads while the window is built, and the Windows media controls connect after the first frame. A second file reaches an open Pylon three times faster.

## 2.0.3

<!-- ru -->
**Совместный просмотр**
- **Новый плеер в браузере.** Страница приглашения теперь — полноценный плеер: большая картинка, своя панель (пауза у всех, громкость, картинка в картинке, полный экран, клавиши пробел / F / M), полоса времени хоста (клик — перемотка у всех), уведомления «Аня поставила на паузу», ваше имя, счётчик зрителей. Для музыки вместо чёрного экрана — название и визуализатор.
- **Гости больше не отваливаются при переключении трека.** Раньше после смены песни или видео у хоста картинка у гостей замирала. Теперь Pylon и браузер сами переподключаются к потоку, а если картинка встала дольше чем на 4–5 секунд, тоже.
- **У хоста не двоится звук.** Во время показа звук уходил на устройство Windows по умолчанию, а не на выбранное (у кого выбраны наушники — играло и в колонках). Теперь он идёт туда, куда выбрано, и ползунок громкости работает во время показа.
- **Удобнее включать и выключать.** Пока идёт показ, в заголовке окна горит «● В эфире · 2» (сколько смотрят); по клику — скопировать ссылку, показать приглашение или остановить. То же — в меню ⋯ → Смотреть вместе.

**Исправления**
- **Субтитры из речи снова работают.** В новых сборках whisper.cpp лежит старый `main.exe`, который только пишет «устарел» и выходит, и Pylon запускал его («whisper.cpp завершился с кодом 1»). Теперь берётся `whisper-cli.exe`.
- **Субтитры из речи на видеокарте NVIDIA действительно считаются на видеокарте.** Скачиваемая сборка для CUDA 11.8 не содержала нужных библиотек, и всё тихо шло на процессоре. Теперь скачивается сборка CUDA 12 (около 650 МБ), старая заменяется при первом запуске.

<!-- en -->
**Watch Together**
- **A new player in the browser.** The invite page is now a proper player: a big picture, its own controls (pause for everyone, volume, picture in picture, fullscreen, Space / F / M keys), the host's timeline (a click moves everyone), notes like "Ann paused", your name, a viewer count. Music shows its title and a visualizer instead of a black screen.
- **Guests no longer drop out when the host changes tracks.** The guests' picture used to freeze after the host's next song or video. Pylon and the browser now open the stream again on their own, and also when the picture stands still for 4-5 seconds.
- **The host no longer hears double.** While sharing, sound went to Windows' default device instead of the chosen one (headphones chosen: the speakers played too). It now goes where it should, and the volume slider works while sharing.
- **Easier to turn on and off.** While sharing, the title bar shows "● On air · 2" (how many are watching); a click copies the link, shows the invite or stops. The same in ⋯ → Watch Together.

**Fixes**
- **Subtitles from speech work again.** Newer whisper.cpp builds still carry an old `main.exe` that only says it's deprecated and quits, and Pylon ran that one ("whisper.cpp stopped with code 1"). It now runs `whisper-cli.exe`.
- **Subtitles from speech on an NVIDIA card really run on the card.** The CUDA 11.8 build Pylon downloaded lacked the libraries it needs, so everything quietly ran on the CPU. Pylon now downloads the CUDA 12 build (about 650 MB) and replaces the old one on first use.

## 2.0.2

<!-- ru -->
**Исправления**
- **Песни и видео больше не обрываются раньше конца.** Вывод звука DirectSound в libVLC выбрасывал то, что ещё не доиграло в буфере, поэтому у каждого файла терялись последние полсекунды–секунда (последняя нота, хвост фразы). Теперь звук идёт через waveOut и доигрывает до самого конца. Громкость на каждом положении ползунка та же, что раньше, выбранное устройство вывода сохраняется. Если что-то звучит не так, DirectSound можно вернуть: Настройки → Аудио → «Вывод звука».
- **Мягкая пауза без хрипа.** Затухание при паузе и продолжении шло крупными ступеньками, и они слышались как хрип. Теперь оно ровное. Убран и щелчок в конце плавного перехода между песнями.

**Новое**
- **Без пауз между песнями.** Следующая песня начинается ровно тогда, когда заканчивается текущая, без тишины на стыке. Концертные и сведённые альбомы звучат слитно. Можно выключить в Настройки → Воспроизведение.

<!-- en -->
**Fixes**
- **Songs and videos no longer stop short of their end.** libVLC's DirectSound output threw away what was still in its buffer, so every file lost its last half second to a second (the last note, the end of a line). Sound now goes through waveOut and plays to the very end. Every slider position is as loud as before, and the chosen output device is kept. If something sounds wrong, DirectSound can be brought back: Settings → Audio → "Audio output".
- **Soft pause without crackle.** The fade on pause and resume went in coarse steps that were heard as crackle; now it's smooth. The click at the end of a crossfade is gone too.

**New**
- **No gaps between songs.** The next song starts right as this one ends, with no silence at the seam. Live and mixed albums play as one. It can be turned off in Settings → Playback.

## 2.0.1

<!-- ru -->
**Новое**
- **Умный переход между песнями.** Переход начинается там, где песня затихает, а не в самом конце файла, а следующая песня начинается сразу с музыки, без тишины в начале. Раньше при песне с тихим хвостом между треками бывало почти 3 секунды тишины, теперь их нет.
- **Внутри одного альбома без перехода.** Песни одного альбома идут друг за другом, как задумано (концертные и сведённые альбомы не смешиваются). Включается отдельно: Настройки → Воспроизведение → «Переход внутри альбома».
- **Мягкая пауза.** Музыка на мгновение плавно затихает и нарастает при паузе, продолжении и переключении песни, а не обрывается на полузвуке. Можно выключить там же.

**Исправления**
- **Видео 60 кадров/с больше не замедляется после перемоток.** H.264 с B-кадрами (так сжато большинство скачанных видео) после второй перемотки начинал показывать около 30 кадров в секунду вместо 60 и так и оставался. Теперь 60, а после перемотки картинка идёт через 0,05–0,2 с. Записи OBS в H.264 тоже: 0,16 с вместо 1–2 с.
- **Перемотка в TS, M2TS, MPG и VOB без замирания картинки.** В этих форматах нет списка ключевых кадров, и после перемотки картинка ждала следующий (до 2 с). Теперь Pylon сам находит ближайший ключевой кадр и перематывает на него, как MPC-HC: картинка через 0,16–0,2 с (MPG/VOB — до 0,5 с). Касается записей с ТВ-тюнеров, IPTV, камер (AVCHD) и DVD.

<!-- en -->
**New**
- **Smart crossfade.** The crossfade starts where the song goes quiet, not at the very end of the file, and the next song starts right with the music, past its silence. A song with a quiet tail used to leave almost 3 seconds of silence between tracks; now there is none.
- **No crossfade within an album.** Songs of one album follow each other as intended (live and mixed albums aren't blended). It can be turned on in Settings → Playback → "Crossfade within an album".
- **Soft pause.** Music fades out and in for a moment on pause, resume and skip instead of stopping mid-sound. It can be turned off there too.

**Fixes**
- **60 fps video no longer slows down after seeking.** H.264 with B-frames (how most downloaded videos are encoded) dropped to about 30 frames a second after the second seek and stayed there. Now it plays at 60, and after a seek the picture carries on in 0.05–0.2 s. OBS recordings in H.264 too: 0.16 s instead of 1–2 s.
- **Seeking in TS, M2TS, MPG and VOB without a frozen picture.** These formats have no list of keyframes, so after a seek the picture waited for the next one (up to 2 s). Now Pylon finds the nearest keyframe itself and seeks to it, as MPC-HC does: the picture carries on in 0.16–0.2 s (MPG/VOB up to 0.5 s). For TV tuner and IPTV recordings, camcorders (AVCHD) and DVDs.

## 2.0.0

<!-- ru -->
**Новое**
- **Вторые субтитры.** Сверху картинки можно показать ещё одни субтитры, например перевод рядом с оригиналом, чтобы учить язык. Подходит файл рядом с видео, любой выбранный файл или дорожка внутри видео. Субтитры → Вторые субтитры.
- **Автосинхронизация субтитров.** Если субтитры отстают или спешат, Pylon сам находит, где в видео говорят, и сдвигает их. Исправляет и разную частоту кадров (23,976 ↔ 25). Исправленная копия сохраняется рядом с оригиналом (`.synced.srt`). Субтитры → Синхронизировать субтитры автоматически.
- **Субтитры из речи.** Если субтитров нет совсем, Pylon делает их из речи в видео через whisper.cpp, на вашем компьютере и без интернета после первой загрузки. На видеокартах NVIDIA работает быстрее. Можно сразу перевести на английский. Субтитры → Субтитры из речи…
- **Редактор тегов.** Название, исполнитель, альбом, год, номер, жанр и обложка (с компьютера или найденная в интернете). Правой кнопкой по песне → Изменить теги…
- **Предыдущий кадр:** клавиша `,` (в раскладке MPC-HC `Ctrl+←`).
- **Super Resolution и HDR из SDR** включаются прямо из меню Видео, без похода в настройки.
- **Сообщить о проблеме.** Меню ⋯ → Сообщить о проблеме…: Pylon собирает архив с версиями, видеокартой и журналами ошибок (без названий файлов, паролей и ключей) и открывает страницу GitHub, куда его приложить.
- **Совместный просмотр без Pylon.** На странице приглашения появились кнопки «Смотреть в браузере» (прямо на странице, ничего ставить не надо) и «Скачать Pylon».

**Исправления**
- **Картинка больше не замирает после перемотки.** У записей OBS и других «фрагментированных» MP4 звук после перемотки шёл сразу, а картинка стояла 1–2 секунды. Теперь картинка продолжается почти мгновенно (~0,1 с), как в MPC-HC.
- **Видео открывается быстрее** примерно на 0,6–0,9 с, когда Pylon запускают двойным щелчком по файлу: видеодрайвер готовится, пока строится окно, и файл начинает открываться, не дожидаясь, пока окно нарисуется.

<!-- en -->
**New**
- **A second subtitle.** Show another subtitle at the top of the picture, such as a translation next to the original for learning a language. It can be a file beside the video, any file you choose, or a track inside the video. Subtitles → Second Subtitle.
- **Automatic subtitle sync.** When subtitles run early or late, Pylon finds where people speak in the video and shifts them to match. It also fixes a frame-rate mix-up (23.976 ↔ 25). The fixed copy is saved beside the original (`.synced.srt`). Subtitles → Sync Subtitles Automatically.
- **Subtitles from speech.** When a video has no subtitles at all, Pylon makes them from its speech with whisper.cpp, on your computer and offline after the first download. Faster on NVIDIA cards. It can translate into English as well. Subtitles → Subtitles from Speech…
- **Tag editor.** Title, artist, album, year, track number, genre and cover (from your computer or found online). Right-click a song → Edit Tags…
- **Previous frame:** the `,` key (`Ctrl+←` in the MPC-HC layout).
- **Super Resolution and HDR from SDR** can be switched on right from the Video menu.
- **Report a problem.** ⋯ menu → Report a Problem…: Pylon packs a zip with versions, graphics card and error logs (no file names, passwords or keys) and opens the GitHub page to attach it to.
- **Watch Together without Pylon.** The invite page has "Watch in the browser" (right on the page, nothing to install) and "Download Pylon" buttons.

**Fixes**
- **The picture no longer freezes after a seek.** With recordings from OBS and other "fragmented" MP4s, the sound carried on right after a seek but the picture stood still for 1–2 seconds. Now it carries on almost at once (~0.1 s), as in MPC-HC.
- **Videos open faster,** by about 0.6–0.9 s when Pylon is started by double-clicking a file: the graphics driver gets ready while the window is built, and the file starts opening without waiting for the window to be drawn.

## 1.9.14

<!-- ru -->
**Исправления**
- **Вход в YouTube через браузер.** Если YouTube не принял выбранный вход (устаревший или из профиля, где вы не вошли), Pylon больше не повторяет одну и ту же ошибку: он говорит, что вход не сработал, и предлагает выбрать другой профиль. Рядом с каждым профилем видно, когда им пользовались в последний раз («сегодня», «47 дн. назад»). Наверху стоит тот, что используется сейчас, остальные идут по свежести.

<!-- en -->
**Fixes**
- **Signing in to YouTube through your browser.** When YouTube turns down the sign-in you chose (out of date, or from a profile that isn't signed in), Pylon no longer repeats the same error: it says that sign-in didn't work and offers to pick another profile. Each profile shows when it was last used ("used today", "used 47 days ago"). The one in use comes first, the rest by freshness.

## 1.9.13

<!-- ru -->
**Новое**
- **Вход в YouTube через браузер.** Когда YouTube просит войти (видео 18+ или «подтвердите, что вы не бот»), Pylon спрашивает, откуда взять вход: из основного браузера, из другого установленного, из нужного профиля или из файла cookies.txt. Потом песня включается снова. Профиль, которым пользуется основной Firefox, стоит в списке первым. Если браузер не отдал свой вход (Chrome или Edge открыты либо заблокированы), Pylon объясняет, что сделать. Выбор меняется в Настройки → Сеть.
- **Визуализатор под обложкой окрашивается в цвет обложки,** как полноэкранный. Без обложки остаётся цвет темы.

**Исправления**
- Полоска перемотки снова в цвете темы, как раньше. В 1.9.12 по ошибке в цвет обложки перекрасилась она, а не визуализатор.

<!-- en -->
**New**
- **Sign in to YouTube through your browser.** When YouTube wants you signed in (age-restricted videos, or "confirm you're not a bot"), Pylon asks where to take the sign-in from: your main browser, another installed one, a particular profile, or a cookies.txt file. Then the song plays again. The profile your main Firefox uses comes first in the list. When a browser won't give up its sign-in (Chrome or Edge open or locked), Pylon says what to do. The choice can be changed in Settings → Network.
- **The visualizer under the cover takes the cover's color,** like the full-screen one. Without a cover it keeps the theme's color.

**Fixes**
- The seek bar is back in the theme's color. In 1.9.12 it was recolored by mistake instead of the visualizer.

## 1.9.12

<!-- ru -->
**Новое**
- Полоска перемотки у музыки окрашивается в цвет обложки, как анимация на фоне. Без обложки остаётся цвет темы.

**Исправления**
- Обложки песен из интернета (Spotify, YouTube, Deezer) не показывались в самом плеере, хотя были в списке и в Discord. Теперь показываются, а обложка, найденная уже во время песни, появляется сразу.
- Если YouTube иногда отклоняет поток (ошибка 403), Pylon один раз получает новый адрес и продолжает с того же места, вместо того чтобы пропускать песню.

<!-- en -->
**New**
- The seek bar takes the cover's color for music, like the animation behind it. Without a cover it keeps the theme's color.

**Fixes**
- Covers of songs from the web (Spotify, YouTube, Deezer) didn't show in the player itself, though the list and Discord had them. They show now, and a cover found while the song plays appears at once.
- When YouTube now and then turns a stream down (error 403), Pylon fetches a fresh address once and carries on from the same place instead of skipping the song.

## 1.9.11

<!-- ru -->
**Исправления**
- **Песни из плейлистов снова играют как музыка.** В 1.9.9 песни из импортированных плейлистов (а ещё радио и поиска) при включённом видео открывались как клипы: без текста, без музыкального экрана, не скробблились и попадали в «Продолжить просмотр». Теперь песня — это всегда песня: только звук, текст, обложка. Ссылки music.youtube.com тоже открываются как песни. История, записанная с этой ошибкой, исправляется сама.
- **Если оригинальный релиз не нашёлся,** Pylon сначала ищет у того же исполнителя другую запись этой песни (альбомную, ремастер) и только потом обычное видео. Если найденная запись длиннее или короче оригинала, Pylon подсказывает, как подвинуть текст. В меню «Текст песни» появляется пункт «Текст позже на N с» с разницей во времени, а синхронизацию теперь можно двигать клавишами Shift+G и Shift+H.
- Песня, которой нет на YouTube, больше не останавливает плейлист: Pylon переходит к следующей. После трёх неудач подряд он останавливается, чтобы не пролистать весь список, если YouTube недоступен.
- Текст для песни из плейлиста ищется по длине оригинала, а не найденной записи: клип со вступлением больше не путает поиск, а заранее найденный текст подхватывается сразу.

<!-- en -->
**Fixes**
- **Songs from playlists play as music again.** In 1.9.9, songs from imported playlists (and from the radio and the search) opened as clips when video was on: no lyrics, no music view, no scrobbles, and they landed in Continue Watching. A song is now always a song: its sound only, with lyrics and cover. music.youtube.com links open as songs too. History written down during the bug repairs itself.
- **When the original release isn't found,** Pylon first looks for another recording of the song by the same artist (the album version, a remaster), and only then for a plain video. When the recording runs longer or shorter than the original, Pylon says how to shift the lyrics. The Lyrics menu gets a "Lyrics Later by N s" item with the difference, and the timing can now be moved with Shift+G and Shift+H.
- A song that isn't on YouTube no longer stops the playlist: Pylon moves on to the next one. After three misses in a row it stops, so it doesn't skip through the whole list while YouTube is unreachable.
- Lyrics for a playlist song are looked up by the original's length, not the found recording's: a clip with an intro no longer throws the search off, and lyrics found ahead are used at once.

## 1.9.10

<!-- ru -->
**Новое**
- **Плейлисты офлайн.** Правый клик по плейлисту → «Скачать для офлайна»: песни из интернета сохраняются в папку (по умолчанию «Музыка\Pylon», меняется в Настройки → Библиотека) и дальше играют сразу, без сети и прокси, с теми же названиями, обложками и текстами. Новые песни, которые придут при обновлении плейлиста из Spotify, тоже скачиваются.
- **YouTube Music в поиске.** Поиск по библиотеке показывает под вашими файлами песни из YouTube Music с обложками: щелчок включает песню, а правый клик ставит её следующей, в очередь или запускает по ней радио. Отключается в Настройки → Библиотека.
- **Обложка в Discord.** В статусе «Слушает» видна обложка песни: для песен из Spotify и YouTube — их собственная, для своих файлов — обложка альбома с Deezer.
- **Лайки умнее.** «Нравится» ставит ♥ в Last.fm, а радио после лайков подбирает каждую вторую порцию песен по тому, что вам понравилось.
- **Умные плейлисты учитывают песни из Spotify и радио**, а не только файлы на диске. Добавлен «Давно не слушал»: песни, которые вы слушали часто, но не последний месяц.

**Исправления**
- У плейлистов, импортированных из Spotify раньше, в боковой панели не было обложек. Теперь Pylon сам подтягивает недостающие обложки песен, а плейлист без своей обложки показывает обложку первой песни.

**Быстрее**
- Библиотека больше не переписывается целиком на диск при каждом изменении (сыгранная песня, найденная обложка, порция радио). Изменения собираются и записываются раз в полторы секунды в фоне и при выходе. С большой папкой музыки окно больше не подтормаживает.
- Песни из Spotify и радио сопоставляются с вашими файлами через указатель по названиям, а не перебором всей библиотеки.
- Кэш миниатюр больше не растёт без предела.

<!-- en -->
**New**
- **Offline playlists.** Right-click a playlist → Download for Offline: its songs from the web are saved into a folder (Music\Pylon by default, changeable in Settings → Library) and then play at once, without a connection or a proxy, with the same names, covers and lyrics. Songs a Spotify update adds later come down too.
- **YouTube Music in search.** The library search lists songs from YouTube Music, with covers, under your own files: a click plays one, a right-click plays it next, queues it or starts a radio from it. It can be turned off in Settings → Library.
- **Cover art in Discord.** "Listening to" shows the song's cover: their own for songs from Spotify and YouTube, the album cover from Deezer for your files.
- **Smarter likes.** Like gives the song a ♥ on Last.fm, and after a like the radio picks every other batch from what you liked.
- **Smart playlists count songs from Spotify and the radio**, not only files on disk. New: Forgotten Favorites, songs you played often but not in the last month.

**Fixes**
- Playlists imported from Spotify with earlier versions had no covers in the sidebar. Pylon now fetches the missing song covers itself, and a playlist without a cover of its own shows its first song's.

**Faster**
- The library is no longer rewritten to disk whole on every change (a song played, a cover found, a radio batch). Changes are gathered and written every second and a half in the background, and on exit. With a big music folder the window no longer stutters.
- Songs from Spotify and the radio find your files through an index by name instead of a pass over the whole library.
- The thumbnail cache no longer grows without limit.

## 1.9.9

<!-- ru -->
**Новое**
- **Радио по песне.** Правый клик по песне → «Радио по этой песне» (или клавиша W): дальше бесконечно играют похожие песни из YouTube Music, а то, что есть у вас в библиотеке, играет из библиотеки. «Нравится» (Y) добавляет песню в «Любимые песни» и ставит следующими похожие на неё, «Не нравится» (Shift+Y) пропускает её, и радио её больше не предложит.
- **Девять новых пословных анимаций текста:** «Цветок», «Блеск», «Пружина», «Каскад», «Фокус», «Сияние», «Машинка», «Качели» и «Круги». У каждой анимации свой шрифт (любой из установленных в Windows), а спетые слова можно красить в цвет обложки: яркость подстраивается так, чтобы текст оставался читаемым и на тёмных, и на бледных обложках.
- **Текст ищется заранее** для каждой песни, даже при закрытой панели, а для следующей — пока играет текущая. В миниплеере текст теперь загорается по словам, пульт для других плееров тоже показывает новые анимации.
- **Spotify:** вход работает сразу, без своего приложения (своё можно указать по желанию), одна кнопка «Войти / Выйти» для Spotify и для Last.fm. После входа плейлист импортируется целиком, с обложкой. Без входа импортируются первые 50 песен, а обложки и коды песен подтягиваются с Deezer.
- **Импортированные плейлисты Spotify обновляются сами:** при запуске и раз в 6 часов.
- **Песни из Spotify ищутся в YouTube Music по коду записи (ISRC):** играет официальный релиз, а не клип, кавер или лирик-видео. Поиск идёт быстрее, а следующие две песни готовятся заранее, поэтому переключение занимает меньше секунды.

**Исправления**
- **Шумы в звуке.** После перемотки DirectSound на мгновение сообщал задержку на 40 мс неверно, и libVLC около 9 секунд «подгонял» звук грубым ресемплером: это звучало как плохое радио. Подгонка отключена, звук после перемотки остаётся чистым. Замерено записью через виртуальный кабель: было 2–7 дБ сигнал/шум после каждой перемотки, стало 68 дБ всё время.

<!-- en -->
**New**
- **Radio by a song.** Right-click a song → Radio by This Song (or press W): similar songs from YouTube Music play on and on, and the ones in your library play from the library. Like (Y) adds the song to Liked songs and puts more like it next; Dislike (Shift+Y) skips it, and the radio never offers it again.
- **Nine new word-by-word lyric animations:** Bloom, Shimmer, Bounce, Cascade, Focus, Aurora, Typewriter, Swing and Ripple. Each animation has its own font (any font installed in Windows), and sung words can take the cover's color, with its brightness adjusted so the text stays readable on dark and pale covers alike.
- **Lyrics are looked up ahead** for every song, even with the panel closed, and for the next song while the current one plays. The miniplayer lights the lyrics word by word, and the remote for other players shows the new animations too.
- **Spotify:** sign-in works out of the box, no app of your own needed (you can still use yours), with one Sign in / Sign out button for Spotify and for Last.fm. Signed in, a playlist comes in whole, with its cover. Without signing in, the first 50 songs come in, with covers and song codes from Deezer.
- **Imported Spotify playlists keep themselves up to date:** at start and every 6 hours.
- **Spotify songs are found on YouTube Music by their recording code (ISRC):** the official release plays, not a clip, cover or lyric video. Finding them is faster, and the next two songs are prepared ahead, so switching takes under a second.

**Fixes**
- **Noise in the sound.** Right after a seek, DirectSound briefly reported its delay 40 ms off, and libVLC spent about 9 seconds "correcting" with a crude resampler that sounded like a bad radio. The correction is off, and the sound stays clean after seeking. Measured on a virtual-cable recording: 2–7 dB signal-to-noise after every seek before, 68 dB throughout now.

## 1.9.8

<!-- ru -->
**Новое**
- **Смотреть вместе — как кооператив на одном экране.** Одна шкала на всех: пауза любого ставит паузу всем, перемотка любого двигает всех. Все видят, кто что сделал, а пока кто-то держит паузу, на экране висит «Аня поставила на паузу — ждём». Имя задаётся в Настройки → Онлайн.
- **Пульт для других плееров можно открыть в любой момент:** «⋯» → «Управлять другим плеером», правый клик или Настройки → Онлайн. У пульта есть кнопка закрытия.
- **Свой прокси для сайтов:** любой формат (http, https, socks4, socks5, socks5h, с логином и паролем) и кнопка «Проверить», которая показывает, открывается ли YouTube и работает ли yt-dlp.
- **Настройки разложены по смыслу:** «Внешний вид» (тема, фон, визуализаторы, окно), «Тексты песен», «Онлайн» (пульт, Spotify, Смотреть вместе, Discord, Last.fm) и так далее. Фон музыки и видео меняется ещё и правым кликом.

**Исправления**
- Песни из плейлистов Spotify снова играют: они находились на YouTube, но через прокси или VPN YouTube отдавал ошибку 403. Теперь поток идёт через тот же прокси.
- Перемотка видео больше не отстаёт от ползунка, а удержание стрелки складывает прыжки.
- Быстрое переключение файлов больше не подвешивает окно.
- Переключатели в настройках больше не дёргаются при перерисовке страницы (режим разработчика, смена темы).
- «Смотреть вместе» больше не показывает себя как включённый пульт телефона.
- Если что-то пошло не так, Pylon не закрывается: ошибка записывается в errors.log, а на экране появляется короткое сообщение.

<!-- en -->
**New**
- **Watch Together plays like split-screen co-op.** One timeline for everyone: anyone's pause pauses all, anyone's seek moves all. Everyone sees who did what, and while someone holds the pause, "Ann paused — waiting for them" stays on screen. Set your name in Settings → Online.
- **The remote for other players opens any time:** ⋯ → Control Another Player, right-click, or Settings → Online. It has a close button.
- **Your own proxy for websites:** any format (http, https, socks4, socks5, socks5h, with a user and password), and a Check button that tells whether YouTube opens and yt-dlp works through it.
- **Settings grouped the way you look for things:** Look & Feel (theme, backgrounds, visualizers, window), Lyrics, Online (the remote, Spotify, Watch Together, Discord, Last.fm) and so on. The music and video background can also be changed with a right-click.

**Fixes**
- Songs from Spotify playlists play again: YouTube had them, but through a proxy or VPN it answered 403. The stream now goes through the same proxy.
- Seeking a video no longer lags behind the slider, and holding an arrow key adds the jumps up.
- Switching files quickly no longer freezes the window.
- Switches in Settings no longer twitch when the page is drawn again (developer mode, theme change).
- Watch Together no longer shows up as the phone remote being on.
- When something goes wrong, Pylon keeps running: the error goes to errors.log with a short note on screen.

## 1.9.7

<!-- ru -->
**Новое**
- **Новые полноэкранные визуализации:** «Био» — живые перетекающие волны вокруг обложки, «Волна» — тонкие кольца гнутся под музыку (по мотивам «Моей волны»), «Цветок» — вращающиеся лепестки, «Круги» — каждый удар баса пускает кольцо. В настройках появилась частота кадров визуализатора: 30, 60 или 120 (в лёгком режиме всегда 30).
- **Пословные стили текста песни:** «Прыжок», «Волна», «Проявление» и «Неон».
- **Пульт для других плееров.** Пока Pylon ничего не играет, а Spotify, Яндекс Музыка или браузер играют, Pylon показывает их песню, обложку и текст с кнопками, перемоткой, перемешиванием и повтором. После входа в Spotify видна и очередь.
- **Смотреть вместе — без файла и откуда угодно.** У кого нет того же файла, тот смотрит поток хоста. Через сервер Pylon друзья подключаются из любой сети по ссылке, а в профиле Discord появляется кнопка «Смотреть вместе».
- **«Добавить в музыку»** в контекстном меню Проводника (подменю с вашими музыкальными папками), в меню трека и в библиотеке. В разделе «Музыка» есть поиск музыки по всему компьютеру.
- **Фон:** у музыки на выбор размытая обложка, цвет обложки или цвет темы, у видео добавлен цвет темы.

**Исправления**
- Текст песни больше не пропадает после открытия боковой панели или смены ширины колонки. Перестройка под новую ширину делается один раз, а не на каждом кадре анимации панели.
- Обложка, вшитая в файл, показывается, даже если libVLC не успел её прочитать.
- Повреждённый кэш текстов больше не закрывает плеер.

<!-- en -->
**New**
- **New full-screen visualizers:** Bio (living, overlapping waves round the cover), Wave (thin rings that bend with the music, after Yandex Music's "My Wave"), Bloom (turning petals) and Ripple (every bass hit sends a ring out). A visualizer frame-rate setting: 30, 60 or 120 (always 30 in light mode).
- **Word-by-word lyric styles:** Jump, Wave, Rise and Neon.
- **A remote for other players.** While Pylon plays nothing and Spotify, Yandex Music or a browser does, Pylon shows their song, cover and lyrics with play / pause, skipping, seeking, shuffle and repeat. Signed in to Spotify, you see its queue too.
- **Watch Together without the file, from anywhere.** Friends without the same file watch the host's stream. Through Pylon's server they join from any network with a link, and your Discord profile gets a "Watch together" button.
- **Add to Music** in Explorer's right-click menu (a submenu with your music folders), in the track menu and in the library. The Music section can search the whole computer for music.
- **Background:** music can sit on the blurred cover, the cover's color or the theme's color; video gets the theme's color too.

**Fixes**
- Lyrics no longer vanish after opening the side panel or resizing the column. They are rebuilt for the new width once, not on every frame of the panel's slide.
- Cover art embedded in a file shows even when libVLC didn't get to it in time.
- A damaged lyrics cache no longer closes the player.

## 1.9.6

<!-- ru -->
**Исправления**
- **Звук больше не рвётся после перемотки.** Пересчёт частоты внутри libVLC (speex) после перемотки раскачивал синхронизацию: каждые 0,2 секунды выбрасывались куски звука, а процессор был загружен. Теперь звук идёт через DirectSound на частоте файла, и пересчитывает её сама Windows. По замерам — 2 сбоя вместо 2950 за семь перемоток.
- **Плеер по умолчанию — правда одной кнопкой**, как в 7-Zip: Pylon сам становится программой для всех своих аудио- и видеоформатов, не нужно выбирать каждый формат в настройках Windows. Если Windows какой-то формат защищает, откроется её страница только для него. При удалении Pylon эти привязки убираются.
- Для музыки libVLC больше не пытается подцепить лежащие рядом файлы (.ttml, .lrc) как субтитры.
- Настройка «Качество пересчёта» убрана: пересчитывает Windows.

<!-- en -->
**Fixes**
- **Sound no longer breaks up after a seek.** libVLC's own sample-rate conversion (speex) threw its sync correction into a spiral after seeking: audio dropped every 0.2 s and a core stayed busy. Sound now goes out through DirectSound at the file's own rate and Windows converts it. Measured: 2 sync errors instead of 2950 over seven seeks.
- **Default player really is one button now**, like 7-Zip: Pylon becomes the app for all its audio and video formats without picking each one in Windows' settings. If Windows protects a format, its settings page opens just for that. Uninstalling Pylon removes these links.
- For music, libVLC no longer tries the .ttml and .lrc files beside it as subtitles.
- The "Resampling quality" setting is gone: Windows does the conversion.

## 1.9.5

<!-- ru -->
**Новое**
- **Полноэкранная визуализация** за обложкой, в цветах обложки: «Круг» — лучи вокруг обложки, «Сияние» — мягкие волнистые ленты, «Горизонт» — широкие столбики с отражением. На паузе она тихо «дышит». Включается в Настройки → Интерфейс или правым кликом → «Полноэкранная визуализация». Работает экономно: 30 кадров в секунду, а в свёрнутом окне не рисует ничего.
- Встроенная визуализация VLC (Goom, «Осциллограф» и прочие) убрана: её заменила новая.

**Исправления**
- Полоса спектра и полноэкранная визуализация используют один и тот же анализ звука на кадр.
- Подпись под обложкой читается поверх визуализации.

<!-- en -->
**New**
- **Full-screen visualizer** behind the cover, in the cover's colors: Radial (rays round the cover), Aurora (soft ribbons) and Horizon (wide bars with a reflection). It breathes quietly while paused. Turn it on in Settings → Interface or right-click → Full-screen Visualizer. Kept light: 30 frames a second, nothing while minimized.
- VLC's own visualizations (Goom, scope and the rest) are gone: the new one replaces them.

**Fixes**
- The spectrum strip and the full-screen visualizer share one sound analysis per frame.
- The caption under the cover stays readable over the visualizer.

## 1.9.4

<!-- ru -->
**Новое**
- **Плеер по умолчанию одной кнопкой** — карточка в самом верху Настройки → Общие. Pylon сам забирает все форматы, для которых вы ещё не выбирали программу, а для остальных сразу открывает свою страницу в «Приложениях по умолчанию». Там же видно, сколько форматов уже открывается в Pylon.
- **Подробное скачивание обновления**: размер, скорость и оставшееся время. Этап сборки новой версии из скачанных изменений теперь виден и не выглядит зависанием на 70%. Скачивание можно отменить.
- **Играющий трек в боковой панели** выделен подложкой и «живым эквалайзером» на обложке.
- **Полоса прокрутки у текста песни**: появляется при наведении и прокрутке, её можно тянуть.
- **Новые стили анимации текста** (Настройки → Интерфейс): «Караоке» — простая заливка, легче; «По строкам» — строка загорается целиком, самый лёгкий.
- **Визуализатор на паузе** не исчезает, а тихо «дышит».
- **Переводы на Weblate**: интерфейс можно переводить прямо в браузере; кнопка «Помочь с переводом» — в Настройки → Общие.

**Исправления**
- Текст песни больше не пропадает: после повторной загрузки того же текста все строки становились прозрачными.
- Визуализатор в настройках и в контекстном меню — теперь одна и та же настройка («Выкл / Столбики / Зеркало / Волна / Пульс»), на видео его больше нет. Встроенная визуализация VLC подписана отдельно.
- Понятные названия шагов перемотки: какой прыжок на какие клавиши.

<!-- en -->
**New**
- **Default player in one click**: a card at the top of Settings → General. Pylon takes every format you haven't picked an app for and opens its page in Windows' default apps for the rest, and shows how many formats already open in Pylon.
- **Detailed update download**: size, speed and time left. Assembling the new version from the downloaded changes is shown as its own step instead of looking stuck at 70%, and the download can be cancelled.
- **What's playing in the sidebar** gets a backdrop and bouncing bars over its cover.
- **A scrollbar on the lyrics**: shows on hover and while scrolling, and can be dragged.
- **New lyrics animation styles** (Settings → Interface): Karaoke, a plain fill and lighter; Line by line, whole lines light up and the lightest.
- **The visualizer keeps breathing quietly while paused.**
- **Translations on Weblate**: the interface can be translated in the browser; "Help translate Pylon" is in Settings → General.

**Fixes**
- Lyrics no longer vanish: after the same lyrics were loaded again, every line turned transparent.
- The visualizer in Settings and in the right-click menu is now one setting (Off / Bars / Mirror / Wave / Pulse), and video no longer has one. VLC's own visualization is labelled separately.
- Clearer names for the skip amounts: which jump is on which keys.

## 1.9.3

<!-- ru -->
**Новое**
- **Лёгкий режим** (Настройки → Интерфейс): без размытия и свечения текста, без движущегося фона, анимация спокойнее. Для слабых ноутбуков и экономии батареи.

**Исправления**
- Свёрнутый или убранный в трей Pylon больше ничего не рисует: текст, спектр, полоса перемотки и живой фон останавливаются. Играет только звук.
- Размытый фон считается в десятки раз дешевле при том же виде, спектр обновляется 30 раз в секунду и не создаёт мусор на каждом кадре, а невидимые строки текста не перерисовываются.
- Вместо окна «Что нового» после обновления — короткое сообщение «Pylon обновлён до …», один раз при первом запуске. Список изменений по-прежнему виден в окне «Доступно обновление».

<!-- en -->
**New**
- **Light mode** (Settings → Interface): no blur or glow on lyrics, no moving background, calmer animation. For weak laptops and battery life.

**Fixes**
- Minimized or in the tray, Pylon draws nothing: lyrics, spectrum, seek bar and the moving background stop. Only the sound plays.
- The blurred background costs a fraction of what it did with the same look, the spectrum updates 30 times a second without making garbage every frame, and lyrics lines off screen aren't repainted.
- Instead of the "What's new" window after an update, a short "Pylon updated to …" note, once, on the first start. The changes are still listed in the "Update available" window.

## 1.9.2

<!-- ru -->
**Исправления**
- **Звук без «радиопомех».** Если частота файла не совпадала с частотой звуковой карты (обычные 44,1 кГц на выходе 48 кГц), libVLC пересчитывал её самым грубым способом, без фильтрации, и музыка звучала как радио с плохим сигналом. Теперь используется качественный ресемплер.
- **Выбранное устройство вывода** включается до начала воспроизведения. Раньше переключение на ходу сбивало часы libVLC: он каждые 0,2 секунды выбрасывал куски звука и загружал целое ядро процессора. Смена устройства в настройках теперь продолжает трек с того же места.
- **Меньше нагрузки на процессор.** Текст песни и спектр обновляются 60 раз в секунду, а не с частотой монитора (на 144–240 Гц это было втрое дороже). Полоса перемотки больше не перерисовывает окно на каждом кадре. Всё вместе в 3–5 раз меньше нагрузки во время воспроизведения.
- **Статус в Discord** снова появляется: Pylon ждал ответа, который Discord не присылает, и зависал на подключении.
- **Обложки и тексты** находятся чаще: исполнитель кириллицей теперь совпадает с латиницей в iTunes («Лолита» = «Lolita»), а если iTunes ничего не знает, обложка берётся из Spotify. Файлы без тегов получают исполнителя и название из имени файла («Исполнитель - Название»).
- **Узнавание песни** запускается и для файлов, у которых не нашлась обложка, и не повторяется по кругу.
- **«Что нового»** больше не показывается при каждом запуске, если диск был переполнен: настройки и библиотека записываются через временный файл, и неудачная запись не портит их.
- **yt-dlp**: зависшее скачивание прерывается через 20 секунд с понятной ошибкой. Песня из импорта Spotify, которая не нашлась на YouTube, показывает причину, а не запускает цепочку ожиданий по всему плейлисту.

<!-- en -->
**Fixes**
- **No more "bad radio" sound.** When a file's sample rate differed from the sound card's (the usual 44.1 kHz on a 48 kHz output), libVLC converted it the crudest way, with no filtering. A proper resampler is used now.
- **The chosen output device** is set before playback starts. Switching it on a playing stream threw libVLC's clock off: it dropped audio every 0.2 s and kept a CPU core busy. Changing the device in Settings now carries on from the same spot.
- **Lower CPU use.** Lyrics and the spectrum update 60 times a second instead of at the monitor's rate (three times the work at 144–240 Hz), and the seek bar no longer redraws the window every frame: 3–5× less CPU while playing.
- **Discord status** shows up again: Pylon waited for a reply Discord never sends and hung while connecting.
- **Covers and lyrics** are found more often: a Cyrillic artist now matches iTunes' Latin spelling ("Лолита" = "Lolita"), and when iTunes has nothing the cover comes from Spotify. Untagged files take artist and title from the file name ("Artist - Title").
- **Song recognition** also runs for files whose cover wasn't found, and doesn't repeat over and over.
- **"What's new"** no longer appears at every start after the disk was full: settings and the library are written through a temporary file, so a failed write can't damage them.
- **yt-dlp**: a stalled download stops after 20 s with a clear message, and a Spotify-imported song that isn't on YouTube shows why instead of starting a chain of waits through the whole playlist.

## 1.9.1

<!-- ru -->
**Новое**
- **Раскладки клавиш** (Настройки → Управление → «Раскладка»): как в VLC, как на YouTube (K — пауза, J и L — перемотка) или как в MPC-HC (Alt+Enter, PgUp и PgDn). Ваши собственные сочетания остаются поверх выбранной раскладки.
- **Плеер по умолчанию и типы файлов** теперь легко найти: «⋯» → «Плеер по умолчанию и типы файлов…» и первая страница настроек.
- **Другие языки интерфейса**: перевод — это один JSON-файл в папке lang; Pylon сам находит его и показывает в списке языков. Шаблон со всеми строками: `Pylon.exe --export-strings de.json`.

**Исправления**
- Видно, что выбрано: выбранный вариант в переключателях («Выкл / Слабое / …») — светлая плашка, а включённые кнопки («Повтор», «Перемешать», «Текст» и другие) — с подложкой и точкой снизу, даже с серым акцентом.
- Ползунки эквалайзера, компрессора и пространства меняют звук на лету, без пересборки фильтров: трек больше не прерывается. Короткая пауза остаётся только при включении или выключении самого эффекта.
- Бэк-вокал в текстах подсвечивается по словам, в том числе строки, где поёт только бэк.
- Узнанная песня получает обложку из iTunes, если в базе MusicBrainz её нет.

<!-- en -->
**New**
- **Shortcut layouts** (Settings → Controls → Layout): VLC, YouTube (K pauses, J and L skip) or MPC-HC (Alt+Enter, PgUp and PgDn). Your own shortcuts stay on top of the layout.
- **Default player and file types** are easy to find: ⋯ → Default Player & File Types…, and the first page of Settings.
- **More interface languages**: a translation is one JSON file in the lang folder; Pylon finds it and lists it with the languages. A template with every text: `Pylon.exe --export-strings de.json`.

**Fixes**
- You can see what's selected: the chosen option in segmented switches is a solid chip, and toggle buttons that are on (Repeat, Shuffle, Lyrics and others) get a backdrop and a dot underneath, even with a grey accent.
- Equalizer, compressor and spatializer sliders change the sound as it plays, without rebuilding the filters: the track no longer breaks up. A short gap remains only when an effect itself is switched on or off.
- Background vocals in lyrics light up word by word, including lines sung by the background alone.
- A recognized song gets its cover from iTunes when MusicBrainz has none.

## 1.9.0

<!-- ru -->
**Новое**
- **Spotify.** «⋯» → «Импорт из Spotify» (или ссылка в «Открыть сетевой поток»): плейлист, альбом или трек по ссылке становится плейлистом Pylon. Песни из вашей библиотеки играют с диска, остальные — звуком с YouTube. «⋯» → «Текст для Spotify» — окно с текстом в стиле Spicy Lyrics для того, что сейчас играет в приложении Spotify на этом компьютере; клик по строке перематывает Spotify.
- **Узнавание песни по звуку**, как Shazam: песни без тегов получают название, исполнителя, альбом и обложку (AcoustID + MusicBrainz). Вручную — правый клик → «Узнать песню». Нужно «Загружать названия и обложки из интернета».
- **Субтитры из интернета** (Субтитры → «Найти субтитры в интернете…»): OpenSubtitles, точные совпадения для вашего файла сверху; файл сохраняется рядом с видео.
- **Last.fm**: скробблинг прослушанного, вход через сайт Last.fm (Настройки → Приватность).
- **Статус в Discord**: «Слушает …» / «Смотрит …» в профиле (Настройки → Приватность).
- **Виды визуализации**: столбики, зеркало, волна и «пульс» — мягкие волны, которые дышат с музыкой; выключается и переключается правым кликом → «Визуализация» или в Настройки → Интерфейс.
- **Склейка файлов** (Конвертировать → «Склеить в один файл») через ffmpeg (скачивается при первом использовании, около 200 МБ).
- **Смотреть вместе** («⋯» → «Смотреть вместе»): друзья в той же сети или общем VPN повторяют за вами паузу и позицию.
- **Типы файлов**: окно со всеми значками форматов и кнопкой «Сделать Pylon по умолчанию» (после установки и в Настройки → Библиотека); там же превью в Проводнике для любых форматов через Icaros.
- Плавная прокрутка колесом во всех списках и тонкие полосы прокрутки, которые расширяются под курсором.

**Исправления**
- Поля ввода: текст больше не обрезается и не уезжает от подсказки, поиск в настройках снова виден.
- Эффекты и эквалайзер применяются сразу, без перезапуска движка: больше не дёргаются звук и картинка при каждом движении ползунка.
- Открытие больших папок не подвешивает окно.
- Обновление скачивается с прогрессом прямо в окне «Доступно обновление».
- Переход со старого установщика сохраняет закреплённый в «Пуске» ярлык.
- Настройки: «Дополнительно» показано сразу, без кнопки внизу; нет тёмной полосы сверху и пунктов, которые ничего не делали; ключи для текстов песен — необязательные и убраны в «Дополнительно».
- Spicy Lyrics находит больше песен и перепроверяет ненайденные через неделю.
- Кнопки на панели по умолчанию: добавлены «Повтор», «Перемешать», «Во весь экран» и «Мини-плеер».

<!-- en -->
**New**
- **Spotify.** ⋯ → Import from Spotify (or a link in Open Network Stream): a playlist, album or track link becomes a Pylon playlist. Songs in your library play from disk, the rest as sound from YouTube. ⋯ → Lyrics for Spotify: a window with Spicy-style lyrics for what the Spotify app on this PC is playing; click a line to seek Spotify.
- **Recognize songs by their sound**, like Shazam: songs without tags get title, artist, album and cover (AcoustID + MusicBrainz). By hand: right-click → Recognize Song. Needs "Fetch titles and cover art from the internet".
- **Subtitles from the internet** (Subtitles → Find Subtitles Online…): OpenSubtitles, exact matches for your file first; saved next to the video.
- **Last.fm** scrobbling, signing in on the Last.fm website (Settings → Privacy).
- **Discord status**: "Listening to …" / "Watching …" on your profile (Settings → Privacy).
- **Visualizer styles**: bars, mirror, wave and pulse (soft waves that breathe with the music); switch or turn off with right-click → Visualizer, or in Settings → Interface.
- **Join files** (Convert → Join into one file) through ffmpeg (fetched on first use, about 200 MB).
- **Watch together** (⋯ → Watch Together): friends on the same network or a shared VPN follow your play, pause and position.
- **File types**: a window with every format's icon and "Make Pylon the default" (after installing and in Settings → Library), plus Explorer previews for any format through Icaros.
- Smooth wheel scrolling in every list, and slim scrollbars that widen under the pointer.

**Fixes**
- Text fields: text is no longer clipped or shifted off the placeholder, and the settings search shows what you type.
- Effects and the equalizer apply at once, without restarting the engine: no more stutter on every slider move.
- Opening big folders no longer freezes the window.
- Updates download with a progress bar right in the "Update available" window.
- Moving over from the old installer keeps your Start menu pin working.
- Settings: Advanced options show right away instead of behind a button; no dark band at the top or options that did nothing; lyrics keys are optional and moved to Advanced.
- Spicy Lyrics finds more songs and checks songs it missed again after a week.
- Default control bar: Repeat, Shuffle, Fullscreen and Miniplayer added.

## 1.8.0

<!-- ru -->
**Новое**
- **Пульт с телефона** (меню «⋯» → «Пульт с телефона…»): отсканируйте QR-код телефоном в той же сети — в браузере откроется пульт с паузой, треками, перемоткой на 15 секунд, громкостью и тем, что играет. В адресе секретный ключ: чужие в сети управлять не смогут. Ничего ставить на телефон не нужно.

**Под капотом**
- Каждая сборка проверяет то, что раньше ломалось незаметно: разбор текстов песен с переводами, включение аудиоэффектов и громкость каждого плеера (для плавного перехода и выравнивания).

<!-- en -->
**New**
- **Phone remote** (⋯ menu → Phone Remote…): scan the QR code with a phone on the same network and its browser becomes a remote with play / pause, tracks, 15-second skips, volume and what's playing. The address carries a private key, so others on the network can't take over. Nothing to install on the phone.

**Under the hood**
- Every build now checks what used to break silently: lyrics parsing with translations, audio effects engaging, and per-player loudness (crossfade, measured replay gain).

## 1.7.0

<!-- ru -->
**Видео**
- **«Пропустить заставку»**: кнопка появляется во время главы Intro / Opening, а если глав нет — до отметки, поставленной один раз на всю папку (правый клик → Воспроизведение → «Здесь кончается заставка»). Можно пропускать автоматически.
- **«Следующая серия»**: за 30 секунд до конца или на титрах — кнопка со следующим файлом из очереди или папки, в порядке Проводника («Серия 2» перед «Серия 10»). После видео следующая серия включается сама; выключается в Настройки → Воспроизведение.
- **Лист кадров** (правый клик → Видео → «Лист кадров…»): 16 кадров с метками времени, именем, длительностью и размером в одной PNG, в папке снимков.
- Миниатюры в библиотеке для видео, которые Windows не умеет показывать (FLV, RMVB, VOB и т. п.): кадр берётся через libVLC.
- Безымянные звуковые дорожки подписаны кодеком, каналами, частотой и языком: «Дорожка 2 · AAC · стерео · 48 kHz».

**Тексты песен**
- **Spicy Lyrics работает у всех без настройки**: в Pylon встроен свой публичный ключ. Свой ключ можно указать по желанию.

**Исправления**
- Превью на шкале перемотки больше не может зависнуть в фоне при смене файла (взаимная блокировка внутри libVLC).

<!-- en -->
**Video**
- **Skip Intro**: a button during a chapter named Intro / Opening, or, without chapters, up to a mark set once per folder (right-click → Playback → Intro Ends Here). Can skip automatically.
- **Next Episode**: 30 seconds before the end or during the credits, a button with the next file from the queue or the folder, in Explorer's order ("Episode 2" before "Episode 10"). After a video the next episode plays by itself; turn off in Settings → Playback.
- **Contact sheet** (right-click → Video → Contact Sheet…): 16 frames with times, name, length and size in one PNG, in the snapshot folder.
- Library thumbnails for videos Windows can't preview (FLV, RMVB, VOB and the like): a frame through libVLC.
- Unnamed audio tracks are labeled with codec, channels, rate and language: "Track 2 · AAC · stereo · 48 kHz".

**Lyrics**
- **Spicy Lyrics works for everyone with no setup**: Pylon has its own public key. Your own key is optional.

**Fixes**
- The seek bar preview can no longer hang in the background when the file changes (a lock-up inside libVLC).

## 1.6.0

<!-- ru -->
**Музыка**
- **Перевод текста песни** мелкой строкой под оригиналом — если он есть в файле (TTML из Apple Music с переводами, двуязычный LRC). Выключается в Настройки → Интерфейс → Текст песни.
- **Меню «Текст песни»** (правый клик в режиме музыки): найти текст под другим названием (Spicy Lyrics, затем LRCLIB), открыть свой файл .lrc / .ttml, сдвинуть синхронизацию раньше или позже на 0,25 с. Сдвиг запоминается для каждого трека.
- **Обложки из интернета** для песен без своей: ищутся в iTunes по исполнителю и альбому, видны в окне и в медиа-панели Windows. Работает при включённом «Загружать названия и обложки из интернета».
- **Умные плейлисты**: «Часто слушаю», «Недавно слушал», «Недавно добавлено».
- **«Играть следующим»** в меню любых файлов и папок; в «Сейчас играет» строки перетаскиваются мышью.
- **Одинаковая громкость без тегов**: «Replay Gain → Измеренная» (Настройки → Аудио). Pylon сам измеряет каждую песню (заодно с волной на шкале), а следующую в очереди — заранее, поэтому она сразу звучит на своём уровне. Плавный переход это учитывает.
- **Текст в мини-плеере**: поверх обложки строка, которая сейчас поётся, и следующая.

<!-- en -->
**Music**
- **Lyrics translations** in a small line under the original, when the file carries them (Apple Music TTML with translations, bilingual LRC). Turn off in Settings → Interface → Lyrics.
- **Lyrics menu** (right-click in music mode): find lyrics under another name (Spicy Lyrics, then LRCLIB), open your own .lrc / .ttml, move the timing 0.25 s sooner or later. The offset is remembered per track.
- **Cover art from the internet** for songs without any: looked up on iTunes by artist and album, shown in the window and the Windows media flyout. Needs "Fetch titles and cover art from the internet".
- **Smart playlists**: Most Played, Recently Played, Recently Added.
- **Play Next** in every file and folder menu; drag rows in Now Playing to reorder.
- **Even loudness without tags**: Replay gain → Measured. Pylon measures each song itself (along with the seek bar waveform), and the next one in the queue ahead of time, so it starts at its level. The crossfade keeps it.
- **Lyrics in the miniplayer**: the line being sung and the next one over the cover.

## 1.5.0

<!-- ru -->
**Новое**
- **Иконка в трее** (Настройки → Интерфейс): свёрнутый Pylon прячется в трей; щелчок возвращает окно, правый щелчок — пауза, следующий, предыдущий, выход. Можно запускаться сразу в трее.
- **Карточка трека в углу экрана** при смене песни: обложка, название, исполнитель. Когда показывать — никогда, если окно свёрнуто, или всегда; длительность настраивается.
- **Пауза, когда звучит другое приложение** (Настройки → Воспроизведение): Pylon ставит паузу, пока в другом приложении есть звук (по его индикатору уровня, а не просто открытому потоку), и продолжает через три секунды тишины.
- Закреплённые папки на боковой панели — плитки с первой буквой и своим цветом; порядок меняется через «Выше» и «Ниже».

**Улучшения**
- Спектр подстраивается под громкость записи: тихие мастеринги больше не выглядят плоскими.
- Волна на шкале строится и для очень длинных файлов (аудиокниги): 70-минутный файл готов примерно за 25 секунд, раньше он оставался с декоративной волной.
- Превью на шкале перемотки декодирует видеокарта и прыгает к ключевым кадрам; уже увиденные кадры показываются сразу.
- Убраны настройки, которые ничего не делали (статистика, скины, дерево плейлиста и т. п.).

<!-- en -->
**New**
- **Tray icon** (Settings → Interface): minimizing hides Pylon to the tray; click brings it back, right-click for pause, next, previous, quit. Can start in the tray.
- **Track card in the corner of the screen** when the song changes: cover, title, artist. Never / when minimized / always, with an adjustable duration.
- **Pause while another app plays sound** (Settings → Playback): Pylon pauses while another app makes sound (by its level meter, not just an open stream) and resumes after three quiet seconds.
- Pinned sidebar folders are tiles with their first letter in their own color; reorder them with Move Up / Move Down.

**Improvements**
- The spectrum follows the recording's loudness, so quiet masters no longer look flat.
- The seek bar waveform works for very long files (audiobooks): a 70-minute file is ready in about 25 seconds instead of staying decorative.
- Seek bar previews decode on the GPU and jump to keyframes; frames already seen show at once.
- Settings that did nothing are gone (statistics, skins, playlist tree and the like).

## 1.4.0

<!-- ru -->
**Этап 3**
- **Видео с сайтов**: YouTube, Twitch, VK, Rutube, SoundCloud и ещё около 1800 сайтов. Вставьте ссылку («Открыть сетевой поток» или перетащите), и Pylon сыграет её через yt-dlp. Он скачивается при первой ссылке (Pylon спросит) и обновляется сам. Плейлист или канал попадает в очередь целиком; качество берётся из «Предпочитаемое качество видео». Если сайт просит доказать, что вы не бот, включите «Входить на сайты с cookies из» (Настройки → Сеть).
- **Плавный переход между песнями** (Настройки → Воспроизведение): следующая песня нарастает, пока текущая затихает. У каждой песни своя громкость, так что переход ровный и не трогает общий ползунок громкости.

**Исправления**
- Значок паузы и воспроизведения в режиме музыки появляется на обложке, а не поверх текста песни.

<!-- en -->
**Stage 3**
- **Videos from websites**: YouTube, Twitch, VK, Rutube, SoundCloud and about 1,800 other sites. Paste a link (Open Network Stream, or drop it on the window) and Pylon plays it through yt-dlp, downloaded on the first link (Pylon asks first) and kept up to date. A playlist or channel joins the queue whole; quality follows "Preferred video quality". If a site wants proof you're not a bot, turn on "Sign in to websites with cookies from" (Settings → Network).
- **Crossfade between songs** (Settings → Playback): the next song fades in while the current one fades out. Each song has its own loudness, so the blend is even and the volume slider stays put.

**Fixes**
- In music mode the play / pause badge appears on the cover, not over the lyrics.

## 1.3.1

<!-- ru -->
**Исправления**
- **Аудиоэффекты правда работают.** Компрессор, пространственный звук, сдвиг тона, хорус, караоке, нормализация и ночной режим не включались на обычном выводе звука. Расширение стерео убрано: в libVLC 3 оно не запускается вообще.
- **Нет серых артефактов после перемотки** в тяжёлых видео (например, записи игр 1440p60 HEVC), ни в плеере, ни в превью на полосе перемотки.
- **Spicy Lyrics находит песни сам**: Spotify id ищется по исполнителю и названию через ListenBrainz, Spotify-приложение больше не нужно. Песни, для которых раньше «ничего не нашлось», проверятся заново.

**Новое**
- **Текст песни двигается как в Spicy Lyrics**: у каждого слова пружинные масштаб, подъём и свечение; долгие слоги поются по буквам; в паузах дышат три точки; строки размываются по расстоянию и проясняются под курсором.
- **Папки на боковой панели**: правый клик по папке → «Закрепить на боковой панели».
- **Меню для музыки**: правый клик в режиме музыки — текст песни, добавить в плейлист, показать в проводнике, конвертировать. У «Песен» в библиотеке тоже есть меню.
- Настройки текста песен вынесены в свой раздел «Текст песни» (Настройки → Интерфейс).
- В Проводнике у превью видео — плёнка и значок Pylon в углу, у обложек музыки — значок Pylon.

<!-- en -->
**Fixes**
- **Audio effects really work.** Compressor, spatial audio, pitch, chorus, karaoke, normalizer and night mode didn't engage on the normal audio output. Stereo widening is gone: libVLC 3 can't run it at all.
- **No grey smears after seeking** in heavy video (such as 1440p60 HEVC game recordings), in the player and in the seek bar preview.
- **Spicy Lyrics finds songs by itself**: the Spotify id comes from artist and title through ListenBrainz, no Spotify app needed. Songs that came up empty before are checked again.

**New**
- **Lyrics move like Spicy Lyrics**: every word springs in scale, lift and glow; long syllables are sung letter by letter; three dots breathe in the gaps; lines blur by distance and clear under the pointer.
- **Pin folders to the sidebar**: right-click a folder → Pin to Sidebar.
- **Music menu**: right-click in music mode for lyrics, Add to Playlist, Show in Explorer, Convert. "Songs" in the library has a menu too.
- Lyrics settings have their own "Lyrics" heading (Settings → Interface).
- In Explorer, video thumbnails get film sprockets and a Pylon badge; album art gets the badge.

## 1.3.0

<!-- ru -->
**Новое**
- **Дельта-обновления.** Pylon перешёл на Velopack: при обновлении скачиваются только изменившиеся файлы, обычно несколько сотен КБ вместо 130 МБ. Перезапуск сразу в новую версию.
- **Своя иконка для каждого формата** в Проводнике: MKV, MP4, AVI, MP3, FLAC, OPUS и ещё 27. Превью кадров видео и обложки Windows рисует поверх, как раньше.
- Портативная версия теперь тоже обновляется сама.

**Переход**
- Установка 1.0–1.2 обновится как обычно: новая версия встанет в `%LocalAppData%\Pylon` и удалит старую копию. Настройки, библиотека и ярлык на рабочем столе остаются.

**Исправления**
- Второй запуск Pylon больше не падает, если первая копия запущена с другими правами.

<!-- en -->
**New**
- **Delta updates.** Pylon now uses Velopack: an update downloads only the files that changed, usually a few hundred KB instead of 130 MB, and restarts straight into the new version.
- **An icon for every format** in Explorer: MKV, MP4, AVI, MP3, FLAC, OPUS and 27 more. Windows still draws video frames and album art on top.
- The portable copy updates itself too.

**Moving over**
- A 1.0–1.2 install updates as usual: the new version goes to `%LocalAppData%\Pylon` and removes the old copy. Settings, library and the desktop shortcut stay.

**Fixes**
- Starting Pylon a second time no longer crashes when the first copy runs with different rights.

## 1.2.0

<!-- ru -->
**Новое**
- **Конвертация** (меню «⋯» → «Конвертировать», `Ctrl+R`): MP3, M4A, FLAC, Opus, WAV, MP4 и GIF, сразу пачкой файлов, с прогрессом по каждому.
- **Сохранить отрезок A-B**: отметьте петлю A-B, затем правый клик → «Воспроизведение» → «Сохранить отрезок A-B». Можно мгновенно, без перекодирования, или в GIF.
- **Трансляция на ТВ и телефон** (меню «⋯»): плеер раздаёт то, что играет, по локальной сети. QR-код ведёт на страницу с кнопкой «Открыть в VLC», адрес потока можно вставить в VLC или Kodi на телевизоре. Воспроизведение у вас при этом продолжается.

<!-- en -->
**New**
- **Convert** (⋯ menu → Convert, `Ctrl+R`): MP3, M4A, FLAC, Opus, WAV, MP4 and GIF, many files at once with progress for each.
- **Save an A-B clip**: set the A-B loop, then right-click → Playback → Save A-B Clip. Instant without re-encoding, or as a GIF.
- **Stream to TV / phone** (⋯ menu): Pylon shares what's playing on your local network. The QR code opens a page with "Open in VLC"; the stream address works in VLC or Kodi on a TV. Your own playback keeps going.

## 1.1.1

<!-- ru -->
**Исправления**
- Работают все аудиоэффекты: компрессор, пространственный звук, расширение стерео, сдвиг тона, хорус, караоке и нормализация раньше молча не включались.
- Текст песни больше не обрывается и не уезжает, активная строка стоит по центру, колесо мыши прокручивает текст.
- Боковые панели открываются и закрываются плавно, без рывка в конце.
- Треки переключаются примерно в пять раз быстрее.
- Второй экземпляр Pylon больше не падает при запуске.
- Значок «плей» стоит ровно по центру.

**Новое**
- Тексты из Spicy Lyrics с синхронизацией по словам (нужен ключ API в настройках интерфейса).
- Значок плея или паузы в центре экрана при клике по видео или музыке.
- Проверка обновлений при каждом запуске и окно «Что нового» после обновления.

<!-- en -->
**Fixes**
- Every audio effect works: the compressor, spatial audio, stereo widening, pitch shift, chorus, karaoke and normalizer used to do nothing.
- Lyrics no longer cut off or drift away; the current line stays centered and the wheel scrolls the text.
- Side panels open and close smoothly, without a jump at the end.
- Switching tracks is about five times faster.
- A second copy of Pylon no longer crashes on start.
- The play icon is centered.

**New**
- Word-synced lyrics from Spicy Lyrics (add an API key in Interface settings).
- A play / pause badge in the middle of the picture when you click video or music.
- Updates are checked on every start, and "What's new" appears after updating.

## 1.1.0

<!-- ru -->
Тексты песен в стиле Spicy Lyrics, главы и закладки на шкале, RTX Super Resolution и RTX Video HDR, 360°-видео,
медиапанель Windows, размытый фон вокруг видео, живые фоны, плавный ползунок.

<!-- en -->
Lyrics in the style of Spicy Lyrics, chapters and bookmarks on the seek bar, RTX Super Resolution and RTX Video HDR,
360° video, the Windows media session, a blurred backdrop around video, live backgrounds, a smooth seek bar.
