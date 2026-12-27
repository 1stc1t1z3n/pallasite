# Servidor Pallasite: começa aqui

É um servidor de Metin2. Não precisas de instalar o .NET nem uma base de dados. É uma pré-versão, para experimentar.

**Não vem nenhum dado de jogo** (nem itens, nem monstros, nem mapas, nem cliente). Precisas do teu próprio cliente,
versão 40250 (TMP4), e dos dados dele. Sem isso o servidor arranca, mas não há nada para jogar.

## 1. Verificar e descompactar

Para verificar o ficheiro descarregado, compara o seu SHA-256 com a linha dele em `SHA256SUMS.txt` (Windows PowerShell:
`Get-FileHash <ficheiro>`; Linux: `sha256sum <ficheiro>`).

- **Windows:** botão direito no zip, *Extrair tudo*, para uma pasta dentro da tua pasta de utilizador, por exemplo
  `C:\Users\<o teu nome>\Pallasite`. Não o corras de dentro do zip, nem o ponhas em `Programas` ou na raiz de `C:\`,
  onde outros utilizadores do computador podem ler os teus ficheiros.
- **Linux:** na tua pasta pessoal, `tar -xzf pallasite-server-<versão>-linux-x64.tar.gz` e abre um terminal na pasta
  nova.

## 2. Juntar os dados de jogo

Põe estes três ficheiros na pasta `data`:

| Ficheiro | De onde vem |
|---|---|
| `item_proto` | `dump_proto.exe`, uma ferramenta de terceiros (ver abaixo); o ficheiro fica ao lado do programa |
| `mob_proto` | o mesmo programa |
| `atlasinfo.txt` | um ficheiro de texto com uma linha por mapa: nome, x, y, largura, altura |

O `dump_proto.exe` **não faz parte do cliente**: é uma ferramenta feita por outras pessoas, que tens de arranjar por
tua conta. Costuma vir em conjuntos de edição do cliente, como `Eternexus\--dump_proto--\dump_proto.exe`.

`atlasinfo.txt` para os três mapas iniciais do jogo original (confirma que correspondem aos teus mapas):

```
metin2_map_a1	409600	896000	4	5
metin2_map_b1	0	102400	4	5
metin2_map_c1	921600	204800	4	5
```

Os outros ficheiros são opcionais (monstros nos mapas, lojas, experiência). A lista está em `data\README.txt`.

## 3. Criar a primeira conta

Faz isto antes de arrancar o servidor. Para juntar contas mais tarde, **para primeiro o servidor**.

Na mesma pasta, duplo clique em `create-account.cmd` (Linux: `./create-account.sh`). Escreve um nome e uma palavra-passe
(4 a 16 caracteres; enquanto a escreves não aparece nada). Aponta o código de apagar personagens que ele mostra.

A conta `admin` / `admin` não funciona aqui: a palavra-passe é pública e o servidor desativa-a.

## 4. Arrancar

- **Windows:** duplo clique em `start-server.cmd`. Se o Windows disser que protegeu o computador, é porque o programa
  não está assinado: avança (*Mais informações*, *Executar mesmo assim*) só se o descarregaste da página *Releases*
  do projeto.
- **Linux:** `./start-server.sh`

Está pronto quando aparecerem estas duas linhas:

```
Start listening for connections on 127.0.0.1:11002 (auth)
Start listening for connections on 127.0.0.1:13001 (game)
```

Alguns avisos antes delas são normais: a base de dados está a ser criada e o servidor diz que ficheiros opcionais não
encontrou. Um aviso sobre `item_proto`, `mob_proto` ou `atlasinfo.txt` quer dizer que a pasta `data` não está
completa. `127.0.0.1` quer dizer que **só este computador se consegue ligar**.

## 5. Ligar o cliente

No teu cliente, o `serverinfo.py` tem de apontar para o IP `127.0.0.1`, porta de autenticação `11002` e porta do canal
`13001`. O ficheiro completo e como voltar a empacotar (em inglês):
<https://github.com/1stc1t1z3n/pallasite/blob/main/docs/docs/Getting%20Started/client.md>.

## Parar

Carrega em **Ctrl+C** na janela do servidor e espera pela linha `Write-behind stopped` com `0 not written`. Não feches
só a janela: as últimas alterações podem não ficar gravadas. Se o Windows perguntar se queres *terminar o ficheiro
batch*, o servidor já parou.

## Cópias de segurança

As contas e as personagens estão em `data/database.db`. Para o servidor e copia todos os ficheiros cujo nome começa por
`database.db` para um sítio seguro. Para repor, para o servidor e volta a pô-los lá.

## Atualizar sem perder dados

1. Para o servidor e faz uma cópia de segurança.
2. Descompacta a versão nova numa pasta **nova**.
3. Copia da pasta `data` antiga para a nova tudo **menos** `quests/shipped`.
4. Se criaste o `appsettings.Production.json`, copia-o também.
5. Arranca a nova. Ela atualiza a base de dados sozinha. Uma versão antiga pode não conseguir ler uma base de dados já
   atualizada, por isso guarda a cópia.

## Jogar a partir de outros computadores

Por omissão o servidor só aceita este computador. Para a tua **rede local**, cria um ficheiro chamado
`appsettings.Production.json` ao lado do programa, com o endereço deste computador nessa rede (Windows: `ipconfig`,
*Endereço IPv4*), e reinicia:

```json
{ "Hosting": { "IpAddress": "192.168.1.20" } }
```

Os outros computadores usam esse endereço no `serverinfo.py`. **As palavras-passe também não vão cifradas na rede
local**, por isso faz isto só numa rede em que confias. Se o sistema perguntar se o programa pode receber
ligações, permite só nas redes privadas.

**Abrir para a Internet é outra coisa e não está aqui explicado.** Isto é uma pré-versão; qualquer pessoa no mundo
podia tentar ligar-se, e o cliente original não cifra o que envia, palavras-passe incluídas. Não abras portas no router
se não sabes cuidar de um servidor público.

## Problemas habituais

| O que vês | O que fazer |
|---|---|
| *address already in use* ou *only one usage of each socket address* | já há um servidor a correr, ou outro programa usa a porta 11002 ou 13001. Fecha-o. Neste pacote estas portas são fixas |
| avisos sobre `item_proto`, `mob_proto`, `atlasinfo.txt` | os ficheiros não estão em `data` ou têm outro nome (o Windows pode esconder o `.txt`) |
| o cliente faz login mas não entra no mundo | o `atlasinfo.txt` não tem o mapa ou não corresponde aos teus mapas |
| palavra-passe errada com `admin` / `admin` | é o esperado: cria a tua conta (passo 3) |
| *The database is busy* no `create-account` | para primeiro o servidor e volta a correr |
| todos os logins são recusados depois de muitas tentativas erradas | espera 5 minutos |
| Linux: *Couldn't find a valid ICU package* | instala a biblioteca ICU da tua distribuição (`libicu`) |
| Linux: *Permission denied* | `chmod +x Pallasite.Single *.sh` |

O registo do servidor também fica na pasta `logs`.

## Licença e código

O Pallasite usa a Mozilla Public License 2.0 (ficheiro `LICENSE`); o resto que vem no download está em
`THIRD-PARTY-NOTICES.txt`. O código deste programa está em
<https://github.com/1stc1t1z3n/pallasite>, na etiqueta da versão que descarregaste. É um projeto independente, sem
ligação à Webzen nem à Gameforge.
