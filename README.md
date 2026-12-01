# WACUP Baixar e Tocar

Aplicativo de desktop para Windows que recebe links de áudio e playlists, prepara os arquivos e os envia ao **WACUP**. O WACUP continua responsável pela reprodução, pelos controles de áudio e pela skin usada no player.

## Requisitos

- Windows 10 versão 1809 ou posterior, ou Windows 11, de 64 bits com .NET Framework 4.8.
- WACUP de 32 bits instalado em `C:\Program Files (x86)\WACUP`, com o executável `wacup.exe`.
- `ffmpeg.exe` e `ffprobe.exe` na pasta `%APPDATA%\WACUP\WACUP_Tools`.
- Conexão com a internet para consultar playlists e baixar faixas que ainda não estão no computador.

A interface e a lógica são escritas em C#. O aplicativo chama as ferramentas diretamente e não precisa abrir o PowerShell durante o uso. O terminal aparece abaixo apenas para compilar o projeto.

O auxiliar localiza `yt-dlp.exe` ou a cópia antiga `yt-dlp_x86.exe` na pasta de ferramentas, junto ao aplicativo ou no `PATH`. Se não encontrar, baixa a versão oficial para Windows e confere o SHA-256 publicado pelo projeto antes de instalar em `%APPDATA%\WACUP\WACUP_Tools`. FFmpeg e FFprobe continuam sendo fornecidos pela instalação local do WACUP.

## Instalar no Windows

Abra **InstalarWACUPBaixarETocar.exe** ou execute o binário com o argumento **--install**. A instalação é por usuário e cria o atalho **WACUP Baixar e Tocar** no menu Iniciar. O executável instalado fica em **%LOCALAPPDATA%\Programs\WACUPBaixarETocar**. Ao abrir o aplicativo novamente na mesma sessão do Windows, a janela existente é restaurada.

## Como usar

1. Abra `WACUPBaixarETocar.exe`.
2. Cole um link de faixa ou playlist.
3. Para conferir os títulos antes de baixar, clique em **Ver playlist**. Esse botão consulta os metadados e mostra até **10 faixas**.
4. Escolha o modo e, se quiser, altere a **Pasta de download**. A pasta padrão é `Músicas\WACUP Downloads`.
5. Clique em **Baixar e tocar**. O auxiliar abre o WACUP se necessário. O painel **Atividade** mostra os downloads, as faixas reaproveitadas e os erros.

Use **Tema** no canto superior direito para escolher entre 17 paletas escuras e claras. A aparência muda na hora e a escolha fica salva para a próxima abertura. Os nomes são próprios do aplicativo.

| Modo | Comportamento |
| --- | --- |
| **Uma faixa** | Processa apenas a faixa do link e mantém o MP3. |
| **Playlist · baixar tudo** | Baixa ou reaproveita até 10 faixas antes de enviá-las ao WACUP. |
| **Playlist · sob demanda** | Modo padrão. Toca uma faixa por vez, prepara a próxima em paralelo com a reprodução e mantém os MP3. |
| **Sob demanda · apagar depois de tocar** | Prepara a próxima faixa enquanto a atual toca. Remove a entrada temporária do WACUP antes de apagar o arquivo. |

Nos modos sob demanda, use **Anterior** e **Próxima** no auxiliar para mudar a faixa da fila. Nos modos sob demanda, o auxiliar também acompanha quando **Anterior** ou **Próxima** no WACUP seleciona outra faixa já conhecida da fila. Para voltar a uma faixa temporária apagada, use o auxiliar para baixá-la novamente. **Pausar / Retomar** controla a faixa atual no WACUP. **Parar fila** interrompe o processamento depois da operação de download em andamento. Durante a fila sob demanda o auxiliar desativa a repetição e o modo aleatório do player e tenta restaurar os valores anteriores ao sair.

### Executar em segundo plano

Minimize ou feche a janela do auxiliar para deixar a fila rodando na bandeja do Windows, perto do relógio. Dê dois cliques no ícone para reabrir. O menu do ícone também oferece **Pausar / Retomar**, **Abrir mini player** e **Sair do auxiliar**. O mini player fica sempre visível sobre outras janelas e oferece faixa anterior, próxima, pausa e reinício da faixa. Arraste pelo cabeçalho para posicioná-lo. Durante uma playlist ativa, anterior e próxima seguem a fila do auxiliar; fora dela, controlam a playlist atual do WACUP. Ao sair durante uma fila ativa, o auxiliar pede a interrupção da fila e aguarda a operação em andamento antes de fechar.

### Fila com até 10 próximas faixas

A prévia e o modo Baixar tudo usam as primeiras 10 posições. Nos modos sob demanda, o auxiliar consulta novos blocos conforme a reprodução avança. O painel apresenta a faixa atual e até 10 próximas. Role para cima para voltar às faixas anteriores que já foram listadas. Clique em um título para tocar aquela faixa e mudar a posição da fila. Também é possível selecionar uma faixa com o teclado e pressionar Enter.

Ao iniciar a reprodução de uma playlist, o auxiliar limpa a lista aberta do WACUP para que faixas de outra fila não toquem. Quando a playlist termina, limpa a lista novamente. A biblioteca, os arquivos de áudio e o arquivo de playlist salvo continuam disponíveis.

### Biblioteca e arquivos compartilhados

Antes de baixar uma faixa do YouTube, o auxiliar busca uma cópia local pelo ID do vídeo. Ele tenta consultar a biblioteca exportada pelo WACUP e também verifica a playlist salva, as pastas de download e seu catálogo local. A identificação usa o ID presente no nome de arquivo ou, para arquivos da biblioteca que podem ser consultados, o link presente nos metadados. Um MP3 sem nenhuma dessas referências pode passar despercebido.

A playlist exportada é um arquivo `.m3u8` na pasta selecionada. Quando duas playlists usam a mesma faixa local, ambas apontam para o mesmo arquivo. Mover ou apagar esse arquivo manualmente pode invalidar as duas referências. Faixas reaproveitadas não são apagadas pelo modo temporário. Para as faixas baixadas temporariamente, o arquivo `.m3u8` conserva o link de origem.

### Histórico de playlists

Abra **Histórico…** no painel Playlist para ver as playlists tocadas e a data da última reprodução. **Reabrir** recupera o link, a pasta e o modo usados e carrega a prévia. O histórico é local e começa a ser preenchido pelas playlists reproduzidas nesta versão.

Em **Remover…**, escolha se quer apagar também os MP3 ou mantê-los. O auxiliar remove a entrada do histórico, o arquivo de playlist que ele gerou e sua posição de retomada. Se você optar por apagar as músicas, só os MP3 baixados pelo auxiliar para aquela playlist podem ser excluídos. Arquivos reutilizados, modificados ou referenciados por outra playlist encontrada ficam preservados.

### Sessão do YouTube

Clique em **Usar sessão do YouTube…** para selecionar um `cookies.txt` no formato Netscape. Faça login pelo navegador e exporte somente o domínio do YouTube. O auxiliar filtra os cookies de outros sites, passa uma cópia temporária ao `yt-dlp` e remove essa cópia ao fim da operação. **Remover** limpa a seleção da janela. Trate o arquivo original como uma credencial e mantenha-o fora do Git e de pastas compartilhadas.

Uma sessão autenticada pode ajudar quando o YouTube exige login ou verificação. O serviço ainda pode limitar solicitações. [Instruções do yt-dlp para cookies do YouTube](https://github.com/yt-dlp/yt-dlp/wiki/Extractors#exporting-youtube-cookies)

### EQ automático

Marque **EQ automático** para aplicar perfis de Rock, Eletrônica e Pop no WACUP. O auxiliar usa a tag de gênero do arquivo quando ela é conclusiva. Para classificar áudio sem tag de gênero, use uma compilação com o modelo incluído ou escolha **Importar modelo…**. A análise roda localmente na CPU com o Windows ML e usa três amostras do áudio decodificado pelo FFmpeg. Faixas de outros gêneros ou sem classificação confiável mantêm o EQ anterior. O auxiliar tenta restaurar os ajustes do WACUP ao encerrar a fila. O áudio do arquivo fica intacto.

Use **Editar presets…** para ajustar os perfis em **%LOCALAPPDATA%\WACUPBaixarETocar\EQPresets.json**. Cada perfil tem um pré-ganho em dB e dez ajustes de banda, na ordem da esquerda para a direita do equalizador do WACUP. As bandas aceitam ganhos de −12 a +12 dB e o pré-ganho de −18 a 0 dB. Salve o arquivo e inicie uma nova fila para aplicar a configuração. Se o JSON estiver inválido ou incompleto, o auxiliar usa os valores padrão.

O modelo **Discogs-EffNet v1** é de Pablo Alonso-Jiménez, Xavier Serra e Dmitry Bogdanov, do Music Technology Group da Universitat Pompeu Fabra. Os pesos têm cerca de 18 MB e são licenciados sob **CC BY-NC-SA 4.0**, para uso não comercial. O aplicativo usa os pesos originais. O instalador que os inclui roda sem download do modelo durante o uso. A versão é fixada pelo SHA-256 dos pesos, sem atualizações automáticas. [Arquivos oficiais](https://essentia.upf.edu/models/music-style-classification/discogs-effnet/) · [Licença](https://creativecommons.org/licenses/by-nc-sa/4.0/)

Para uma edição sem o modelo incluído, mantenha juntos **discogs-effnet-bsdynamic-1.onnx** e **discogs-effnet-bsdynamic-1.json**, ambos da pasta oficial acima. Clique em **Importar modelo…** e selecione o ONNX. O auxiliar confere a versão e copia os arquivos para **%LOCALAPPDATA%\WACUPBaixarETocar\Modelos**. A importação é local e feita uma vez. Sem o modelo, o EQ ainda pode usar tags de gênero.

### Configurações salvas

O auxiliar salva a pasta de download, o modo escolhido, a opção de EQ, o tema selecionado e os caminhos do modelo importado e do arquivo de cookies em **%LOCALAPPDATA%\WACUPBaixarETocar\Config.json**. O conteúdo dos cookies permanece no arquivo que você selecionou. Se ele for movido ou apagado, o auxiliar mostra que a sessão não foi encontrada. **Remover** esquece o caminho salvo. Edições com o modelo embutido usam a cópia da edição.

## Retomada e solução de problemas

| Sintoma | O que verificar |
| --- | --- |
| **HTTP 429** | O YouTube limitou as solicitações. A fila interrompe novos downloads. Use o mesmo link, pasta e modo para retomar da posição salva quando o acesso voltar. |
| **Sign in to confirm you’re not a bot** | Abra o vídeo no navegador e confirme que ele está acessível. Se estiver usando cookies, confira se o arquivo ainda representa uma sessão válida. |
| **WACUP não abriu** | Teste o atalho **WACUP (32-bit)**. Se o próprio atalho mostrar **WACUP Core Loading Error**, o problema ocorre na inicialização do player. |
| **Não consegui preparar o yt-dlp automaticamente** | Confira a conexão com o GitHub. O painel mostra a pasta onde salvar o `yt-dlp.exe` manualmente. |
| **Ferramenta de áudio ausente** | Restaure `ffmpeg.exe` ou `ffprobe.exe` na pasta `%APPDATA%\WACUP\WACUP_Tools`. |
| **Fim da faixa não confirmado** | O auxiliar preserva o arquivo temporário se não conseguir confirmar a reprodução ou a remoção da entrada. Confira o WACUP e o caminho informado no painel. |
| **A faixa já existe e foi baixada outra vez** | Confira se o arquivo local tem o ID do vídeo no nome ou um link do YouTube nos metadados e se o WACUP o reconhece na biblioteca. |

O catálogo de faixas e a posição das filas ficam em `%LOCALAPPDATA%\WACUPBaixarETocar`. As músicas ficam na pasta escolhida na interface.

## Estrutura

- [src/WacupAuxiliar.cs](src/WacupAuxiliar.cs) contém a interface Windows Forms, o mini player flutuante, a seleção de pasta e sessão e o painel da playlist.
- [src/AutoEqualizer.cs](src/AutoEqualizer.cs) contém leitura de gênero, classificação ONNX e preparação do áudio.
- [src/DownloadQueue.cs](src/DownloadQueue.cs) contém consulta ao `yt-dlp`, catálogo, playlists, retomada e controles de reprodução do player.
- [src/AppThemes.cs](src/AppThemes.cs) contém as paletas selecionáveis da interface.
- [assets/WACUPBaixarETocar.ico](assets/WACUPBaixarETocar.ico) é o ícone do executável, atalho e bandeja; [tools/IconGenerator.cs](tools/IconGenerator.cs) gera os tamanhos do arquivo ICO.

## Compilar

Instale o Windows SDK e o Targeting Pack do .NET Framework 4.8. A partir da raiz do repositório, rode no PowerShell:

```powershell
.\build.ps1
```

Para incluir o modelo fixado no executável e no instalador, indique a pasta que contém os dois arquivos oficiais:

```powershell
.\build.ps1 -ModelDirectory 'C:\caminho\para\os\arquivos-do-modelo'
```

O script valida a versão e a integridade dos pesos, compila, roda o teste de inicialização e gera o executável e o instalador em **bin**. Os arquivos do modelo ficam fora do Git. O uso do aplicativo não exige PowerShell.
