# Koala Shot

Captura de tela para Windows que copia de verdade, inclusive em jogos em tela cheia.

![Painel do Koala Shot](docs/previa.png)

Nasceu para substituir a Ferramenta de Captura do Windows, que às vezes tira o print e não copia nada. O Koala Shot confere se a imagem ficou mesmo na área de transferência e avisa quando não ficou.

## O que faz

- **Captura** de área, janela ativa, monitor onde está o mouse, monitor 1 e monitor 2.
- **Cópia conferida**: depois de copiar, verifica se a imagem está na área de transferência e tenta de novo se outro programa a apagou. Se falhar, avisa em vez de ficar calado.
- **Jogos em tela cheia**: lê a imagem direto da placa de vídeo, sem abrir nada por cima e sem tirar o foco do jogo. A confirmação é só um som.
- **Desenhar sobre o print**: caneta, seta e retângulo, com cores, espessura e desfazer.
- **Recortar a última captura** sem tirar outra foto.
- **Atalhos configuráveis**, dois por ação, que funcionam mesmo quando outro programa já tomou a tecla.
- **Salva em arquivo** (opcional) em `Imagens\Koala Shot` ou na pasta que você escolher.
- **Atualiza sozinho** pelo GitHub.
- Fica na bandeja, ao lado do relógio, e pode iniciar com o Windows.

## Atalhos padrão

| Ação | Atalho |
| --- | --- |
| Selecionar área | `Print Screen` ou `Win+Shift+S` |
| Monitor atual | `Ctrl+Print Screen` |
| Monitor 1 / Monitor 2 | `Win+Shift+1` / `Win+Shift+2` |
| Janela ativa | `Alt+Print Screen` |
| Recortar última | `Shift+Print Screen` |

Todos podem ser trocados na aba **Atalhos**. Se um atalho não funcionar dentro de algum jogo, use **Reabrir como administrador** na aba **Ajustes**.

## Desenhar

Na tela de seleção, aperte `D` (ou clique no lápis) e já pode riscar: a barra de ferramentas abre sobre o monitor inteiro. Para ficar só com um pedaço, use a ferramenta de recorte da barra, antes ou depois de desenhar. A última captura (`Shift+Print Screen`) já abre assim.

| Tecla | O que faz |
| --- | --- |
| `P` / `S` / `R` | Caneta / seta / retângulo |
| `C` | Recortar: arraste a área que fica |
| `Ctrl+Z` | Desfaz o último traço |
| `Enter` ou `Ctrl+C` | Copia com os traços |
| `Esc` | Cancela |

Sem apertar `D`, o print continua instantâneo: soltou o mouse, copiou.

## Como compilar

Requer Windows 10 ou 11 de 64 bits e o [SDK do .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
.\build.ps1
```

O resultado é `app\KoalaShot.exe`, um executável único que já leva o .NET dentro: basta copiar para outro computador e abrir.

## Atualização

O Koala Shot procura versão nova no [GitHub Releases](https://github.com/devkoalaa/koala-shot/releases) ao abrir e de seis em seis horas. Quando acha, baixa o `KoalaShot.exe`, confere o arquivo e troca no lugar; a versão nova vale no próximo início, e um aviso oferece reiniciar na hora. Durante um jogo nada aparece.

O menu da bandeja tem **Procurar atualização**. Para desligar a busca automática, ponha `"AutoUpdate": false` no `koala-shot.json`.

Para publicar uma versão: suba o `<Version>` em `src\KoalaShot.csproj`, faça o commit e o push, e rode:

```powershell
.\release.ps1
```

## Organização

```
src/
  App/        entrada, bandeja, configuração, atualização e log
  Capture/    captura da tela (GDI e Desktop Duplication) e cópia
  Input/      atalhos de teclado
  UI/         painel, seleção de área, avisos e o efeito de vidro
  Interop/    chamadas ao Win32
  Assets/     ícone
design/       fontes do ícone e o script que gera os arquivos
tests/        testes de ponta a ponta
```

## Testes

Os testes abrem o aplicativo de verdade e usam a tela, o mouse e o teclado por alguns segundos; não mexa no computador enquanto rodam.

```powershell
.\build.ps1
dotnet build tests\Harness\Harness.csproj -c Release
.\tests\e2e.ps1
.\tests\games.ps1
```

## Licença

[MIT](LICENSE)
