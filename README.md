# WACUP Baixar e Tocar

Aplicativo de desktop para Windows que recebe links de áudio e playlists, prepara os arquivos e os envia ao **WACUP**. O WACUP continua responsável pela reprodução, pelos controles de áudio e pela skin usada no player.

## Requisitos

- Windows de 64 bits com o .NET Framework 4.x que inclui Windows Forms.
- WACUP de 32 bits instalado em `C:\Program Files (x86)\WACUP`, com o executável `wacup.exe`.
- `yt-dlp_x86.exe`, `ffmpeg.exe` e `ffprobe.exe` na pasta `%APPDATA%\WACUP\WACUP_Tools`. O aplicativo usa as cópias que já estão nessa pasta.
- Conexão com a internet para consultar playlists e baixar faixas que ainda não estão no computador.

A interface e a lógica são escritas em C#. O aplicativo chama as ferramentas diretamente e não precisa abrir o PowerShell durante o uso. O terminal aparece abaixo apenas para compilar o projeto.

## Como usar

1. Abra `WACUPBaixarETocar.exe`.
2. Cole um link de faixa ou playlist.
3. Para conferir os títulos antes de baixar, clique em **Ver playlist**. Esse botão consulta os metadados e mostra até **10 faixas**.
4. Escolha o modo e, se quiser, altere a **Pasta de download**. A pasta padrão é `Músicas\WACUP Downloads`.
5. Clique em **Baixar e tocar**. O auxiliar abre o WACUP se necessário. O painel **Atividade** mostra os downloads, as faixas reaproveitadas e os erros.

| Modo | Comportamento |
| --- | --- |
| **Uma faixa** | Processa apenas a faixa do link e mantém o MP3. |
| **Playlist · baixar tudo** | Baixa ou reaproveita até 10 faixas antes de enviá-las ao WACUP. |
| **Playlist · sob demanda** | Toca uma faixa por vez, prepara a próxima em paralelo com a reprodução e mantém os MP3. |
| **Sob demanda · apagar depois de tocar** | Modo padrão. Prepara a próxima faixa enquanto a atual toca. Remove a entrada temporária do WACUP antes de apagar o arquivo. |

Nos modos sob demanda, use **Anterior** e **Próxima** no auxiliar para mudar a faixa da fila. Voltar para uma faixa temporária que já foi apagada pode exigir novo download. **Pausar / Retomar** controla a faixa atual no WACUP. **Parar fila** interrompe o processamento depois da operação de download em andamento. Durante a fila sob demanda o auxiliar desativa a repetição e o modo aleatório do player e tenta restaurar os valores anteriores ao sair.

### Fila com até 10 próximas faixas

A prévia e o modo Baixar tudo usam as primeiras 10 posições. Nos modos sob demanda, o auxiliar consulta novos blocos conforme a reprodução avança. O painel apresenta a faixa atual e até 10 próximas. Role para cima para voltar às faixas anteriores que já foram listadas. Clique em um título para tocar aquela faixa e mudar a posição da fila. Também é possível selecionar uma faixa com o teclado e pressionar Enter.

### Biblioteca e arquivos compartilhados

Antes de baixar uma faixa do YouTube, o auxiliar busca uma cópia local pelo ID do vídeo. Ele tenta consultar a biblioteca exportada pelo WACUP e também verifica a playlist salva, as pastas de download e seu catálogo local. A identificação usa o ID presente no nome de arquivo ou, para arquivos da biblioteca que podem ser consultados, o link presente nos metadados. Um MP3 sem nenhuma dessas referências pode passar despercebido.

A playlist exportada é um arquivo `.m3u8` na pasta selecionada. Quando duas playlists usam a mesma faixa local, ambas apontam para o mesmo arquivo. Mover ou apagar esse arquivo manualmente pode invalidar as duas referências. Faixas reaproveitadas não são apagadas pelo modo temporário. Para as faixas baixadas temporariamente, o arquivo `.m3u8` conserva o link de origem.

### Sessão do YouTube

Clique em **Usar sessão do YouTube…** para selecionar um `cookies.txt` no formato Netscape. Faça login pelo navegador e exporte somente o domínio do YouTube. O auxiliar filtra os cookies de outros sites, passa uma cópia temporária ao `yt-dlp` e remove essa cópia ao fim da operação. **Remover** limpa a seleção da janela. Trate o arquivo original como uma credencial e mantenha-o fora do Git e de pastas compartilhadas.

Uma sessão autenticada pode ajudar quando o YouTube exige login ou verificação. O serviço ainda pode limitar solicitações. [Instruções do yt-dlp para cookies do YouTube](https://github.com/yt-dlp/yt-dlp/wiki/Extractors#exporting-youtube-cookies)

## Retomada e solução de problemas

| Sintoma | O que verificar |
| --- | --- |
| **HTTP 429** | O YouTube limitou as solicitações. A fila interrompe novos downloads. Use o mesmo link, pasta e modo para retomar da posição salva quando o acesso voltar. |
| **Sign in to confirm you’re not a bot** | Abra o vídeo no navegador e confirme que ele está acessível. Se estiver usando cookies, confira se o arquivo ainda representa uma sessão válida. |
| **WACUP não abriu** | Teste o atalho **WACUP (32-bit)**. Se o próprio atalho mostrar **WACUP Core Loading Error**, o problema ocorre na inicialização do player. |
| **Arquivo necessário ausente** | Confira o caminho mostrado no painel e os três executáveis em `WACUP_Tools`. |
| **Fim da faixa não confirmado** | O auxiliar preserva o arquivo temporário se não conseguir confirmar a reprodução ou a remoção da entrada. Confira o WACUP e o caminho informado no painel. |
| **A faixa já existe e foi baixada outra vez** | Confira se o arquivo local tem o ID do vídeo no nome ou um link do YouTube nos metadados e se o WACUP o reconhece na biblioteca. |

O catálogo de faixas e a posição das filas ficam em `%LOCALAPPDATA%\WACUPBaixarETocar`. As músicas ficam na pasta escolhida na interface.

## Estrutura

- [src/WacupAuxiliar.cs](src/WacupAuxiliar.cs) contém a interface Windows Forms, a seleção de pasta e sessão e o painel da playlist.
- [src/DownloadQueue.cs](src/DownloadQueue.cs) contém consulta ao `yt-dlp`, catálogo, playlists, retomada e comunicação com o player.

## Compilar

No PowerShell, a partir da raiz do repositório:

```powershell
New-Item -ItemType Directory -Path .\bin -Force | Out-Null
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /platform:x64 /optimize+ `
  /r:System.Windows.Forms.dll /r:System.Drawing.dll `
  /r:System.Web.Extensions.dll /r:System.Web.dll `
  /out:.\bin\WACUPBaixarETocar.exe .\src\WacupAuxiliar.cs .\src\DownloadQueue.cs
if ($LASTEXITCODE -ne 0) { throw "Falha na compilação" }
```

O executável fica em `bin\WACUPBaixarETocar.exe`. Para conferir se a janela inicializa com os modos e o padrão esperados:

```powershell
$teste = Start-Process .\bin\WACUPBaixarETocar.exe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
if ($teste.ExitCode -ne 0) { throw "O teste da interface falhou" }
```

Esse teste roda sem consultar o YouTube e sem iniciar uma reprodução. O teste de integração usa o WACUP instalado e uma faixa ou playlist acessível.
