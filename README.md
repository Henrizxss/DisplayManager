# Display Manager

Aplicativo Windows para detectar monitores, salvar perfis de uso e alternar configurações de exibição.

## Download e instalação

1. Baixe o arquivo `DisplayManager-Setup-<versão>.msi` em [Releases](https://github.com/Henrizxss/DisplayManager/releases/latest).
2. Dê dois cliques no arquivo e siga o assistente. O Windows pede permissão de administrador.
3. Se o SmartScreen avisar "O Windows protegeu o computador", clique em **Mais informações → Executar assim mesmo**
   (o instalador não tem assinatura digital).

Não é preciso instalar o .NET. Para desinstalar, use **Configurações → Aplicativos → Aplicativos instalados**.

## Estado atual — 1.0.0

- [x] Estrutura WPF + MVVM
- [x] Visual moderno com gradientes e animações, mascote e ícone próprios
- [x] Tema escuro (preto) e tema claro (paleta do mascote), com opção de seguir o Windows
- [x] Descoberta das telas ativas **e das conectadas, porém desativadas** (`QDC_ALL_PATHS` + `targetAvailable`)
- [x] Criação, edição, duplicação, renomeação e exclusão de perfis
- [x] Armazenamento JSON atômico em `%LOCALAPPDATA%\DisplayManager\profiles.json`
- [x] **Aplicar perfis de verdade**: liga/desliga telas, define a principal, posição, resolução e frequência
- [x] Backup antes de aplicar, confirmação com reversão automática e recuperação de emergência
- [x] Instalador MSI (self-contained, não exige .NET no PC de destino)
- [ ] Atalhos globais
- [ ] Bandeja do sistema e inicialização com Windows

## Requisitos

- Windows 10/11 x64
- .NET 10 SDK
- Visual Studio 2022 ou superior com workload **Desenvolvimento para desktop com .NET**

## Executar

Na pasta raiz:

```powershell
dotnet build
dotnet test .\tests\DisplayManager.Tests\DisplayManager.Tests.csproj
dotnet test .\tests\DisplayManager.IntegrationTests\DisplayManager.IntegrationTests.csproj --filter Category=Hardware
dotnet run --project .\src\DisplayManager\DisplayManager.csproj
```

Os testes de hardware só **validam** configurações com `SDC_VALIDATE`; nunca alteram as telas.

## Gerar o instalador

```powershell
.\build-installer.ps1            # testes + publicação + MSI
.\build-installer.ps1 -SkipTests
```

Resultado: `artifacts\DisplayManager-Setup-<versão>.msi`. O WiX Toolset 5 é baixado automaticamente via NuGet.
O instalador é por máquina (pede elevação), instala em `Program Files\Display Manager`, cria atalhos no
Menu Iniciar e na Área de Trabalho e oferece abrir o app ao final. Os perfis do usuário são preservados
na desinstalação. Para uma nova versão, altere `<Version>` em `DisplayManager.csproj`.

## Como a troca de telas funciona

1. **Validação** do perfil (uma tela principal ativa, telas conectadas).
2. **Backup** da configuração ativa (`QueryDisplayConfig`).
3. **Topologia** (`SetDisplayConfig`): escolhe um caminho por tela com origens exclusivas
   (`DisplayPathSelector`, emparelhamento bipartido que preserva os caminhos já ativos), valida com
   `SDC_VALIDATE` e só então aplica.
4. **Modos e posições** (`ChangeDisplaySettingsEx` em lote): resolução/frequência só se suportadas pelo
   driver; a tela principal fica em (0, 0) e as posições salvas são reaproveitadas quando não se sobrepõem
   (`DisplayLayoutPlanner`).
5. **Verificação** do resultado e **confirmação**: sem confirmar em 15 s (configurável em
   `settings.json`), a configuração anterior é restaurada. Qualquer erro no meio do caminho também restaura.

Se algo der muito errado, o botão de recuperação (ícone de monitor no cabeçalho) ativa todas as telas no modo
Estender — o mesmo que **Win + P → Estender**.

## Arquitetura

- `Models/`: dados de monitor e perfis.
- `Services/`: acesso ao Windows e persistência.
- `Infrastructure/`: interoperabilidade com a API nativa de configuração de vídeo.
- `ViewModels/`: estado e comandos da interface.
- `Themes/`: paletas (`Dark.xaml`, `Light.xaml`), estilos e animações (`Controls.xaml`).
- `Views/`: janela de confirmação.
- `Assets/`: mascote e ícone.
- `installer/`: projeto WiX do MSI.
- `MainWindow.xaml`: camada visual principal.

## Decisões técnicas

A primeira versão usa WPF para manter o aplicativo nativo, leve e simples de depurar. O visual Fluent é implementado com recursos e estilos próprios, sem dependência obrigatória de um framework visual externo.

A descoberta utiliza `QueryDisplayConfig(QDC_ALL_PATHS)` e `DisplayConfigGetDeviceInfo`. Uma tela inativa só é listada quando o driver a informa como disponível (`targetAvailable`) e fornece um caminho de dispositivo — ou seja, há um monitor de fato conectado. Mensagens de alteração da configuração de vídeo e de dispositivos solicitam nova enumeração.

Os perfis usam os caminhos de dispositivo como identificadores e registram estado, tela principal, resolução, frequência e posição. Telas desativadas no momento da criação entram no perfil desligadas e sem modo; ao ligá-las, o Windows escolhe o modo recomendado, a menos que largura/altura/Hz sejam preenchidos.

Os testes unitários usam arquivos temporários e não consultam nem alteram telas. O projeto `DisplayManager.IntegrationTests` consulta a configuração real e valida topologias com `SDC_VALIDATE`, sem aplicá-las.

## Licença

Copyright (c) 2026 Henri Alves. Todos os direitos reservados.

Você pode baixar, instalar e usar o Display Manager gratuitamente e ler o código-fonte.
Não é permitido copiar, modificar, redistribuir ou criar aplicativos derivados deste código sem autorização.
Veja os termos completos em [LICENSE](LICENSE).
