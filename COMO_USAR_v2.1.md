# 📦 Como Usar o Release v2.1

## ✅ O Que Você Recebe

```
VideoDuplicateFinder-v2.1-Performance.zip (~1.2 MB)
├── VideoDuplicateFinder.exe           (Aplicação)
├── VideoDuplicateFinder.dll           (Código compilado)
├── VideoDuplicateFinder.pdb           (Símbolos de debug)
├── CommunityToolkit.Mvvm.dll          (Framework MVVM)
├── System.IO.Hashing.dll              (Cálculo de hashes)
└── VideoDuplicateFinder.runtimeconfig.json (Configuração runtime)
```

## 🚀 Instalação Rápida

### Passo 1: Download
```
1. Download: VideoDuplicateFinder-v2.1-Performance.zip
2. Salve em local seguro (ex: C:\Program Files\VideoDuplicateFinder)
```

### Passo 2: Extrair
```
1. Clique direito no ZIP
2. Extrair para pasta
3. Aguarde conclusão (~30 segundos)
```

### Passo 3: Executar
```
1. Abra pasta extraída
2. Duplo-clique em: VideoDuplicateFinder.exe
3. Aplicação abre em ~3 segundos
```

## 💾 Pré-requisitos

### Obrigatório
- **Windows 10+** (Windows 11 recomendado)
- **.NET 10.0 Runtime** (download automático na primeira execução se não tiver)
- **FFmpeg** (para processamento de vídeos)
  - Download: https://ffmpeg.org/download.html
  - Ou: `winget install FFmpeg` (PowerShell)

### Opcional
- **GPU moderna** (NVIDIA/AMD) para hardware acceleration
- **SSD** (mais rápido que HDD)
- **8GB+ RAM** (para processar muitos vídeos)

## 🎯 Uso Básico

### Exemplo 1: Encontrar Duplicatas em Uma Pasta

```
1. Abra VideoDuplicateFinder.exe
2. Clique "SELECIONAR PASTA"
3. Escolha pasta com vídeos (ex: C:\Meus Vídeos)
4. Marque "Incluir Subpastas" (se desejar)
5. Clique "NOVA ANÁLISE"
6. Aguarde (ver barra de progresso):
   ├─ Lendo metadados: ~1 min
   ├─ Gerando fingerprints: ~15 min
   └─ Comparando: ~5 min
7. TOTAL: ~20 minutos para 2000 vídeos
8. Veja resultados: Duplicatas são agrupadas
```

### Exemplo 2: Resgatar Resultado do Cache (10x Mais Rápido)

```
1. Mesma pasta que antes
2. Clique "LIMPAR" (apaga UI)
3. Clique "NOVA ANÁLISE"
4. Aguarde apenas ~5 minutos
5. Mesmo resultado, muito mais rápido!
```

### Exemplo 3: Adicionar Novos Vídeos

```
1. Coloque novos vídeos na pasta
2. Clique "NOVA ANÁLISE" na mesma pasta
3. Automaticamente:
   ├─ Reutiliza fingerprints conhecidos
   ├─ Processa apenas vídeos novos
   └─ Resultado em ~5-10 minutos
```

## ⚙️ Configurações

### Sensibilidade
```
Alta:        Encontra apenas duplicatas exatas (0.92 threshold)
Média:       Balanço entre precisão e recall (0.85 threshold)
Abrangente:  Encontra versões modificadas (0.75 threshold)
```

### CPU %
```
Slider de 25% a 100%
- 25%:  Economiza energia, aplicação responsiva
- 50%:  Recomendado (padrão)
- 75%:  Mais rápido, usa mais recurso
- 100%: Máxima velocidade, aplicação pode travar
```

### Comparar
```
✅ Visual:  Compara frames visuais (mais importante)
✅ Áudio:   Compara fingerprint de áudio (adicional)
		   Desmarque apenas áudio para 2x mais velocidade
```

### Incluir Subpastas
```
✅ Sim:   Processa vídeos em pastas aninhadas
❌ Não:   Apenas pasta raiz
```

## 📁 Cache

### Localização
```
Windows: %APPDATA%\VideoDuplicateFinder\Cache\
  ├── fingerprints_cache.json   (hashes visuais)
  └── metadata_cache.json        (duração, codec, resolução)
```

### Como Acessar
```
1. Abra Explorador de Arquivos
2. Digite na barra: %APPDATA%
3. Navegue para: VideoDuplicateFinder\Cache\
4. Veja arquivos JSON do cache
```

### Limpar Cache
```
Opção 1 (GUI):
1. Abra a aplicação
2. Vá para: Menu (hamburger) > Limpar Cache
3. Aguarde ~10 segundos

Opção 2 (Manual):
1. Abra pasta: %APPDATA%\VideoDuplicateFinder\Cache\
2. Delete os arquivos JSON
3. Próxima análise será do zero
```

### Tamanho do Cache
```
Para 2000 vídeos:
├─ fingerprints_cache.json: ~50 MB
├─ metadata_cache.json:     ~10 MB
└─ TOTAL:                   ~60 MB
```

## 🔧 Troubleshooting

### Problema: "FFmpeg not found"
```
Solução:
1. Download FFmpeg: https://ffmpeg.org/download.html
2. Ou no PowerShell: winget install FFmpeg
3. Reinicie a aplicação
```

### Problema: ".NET Runtime not found"
```
Solução:
1. Download .NET 10.0: https://dotnet.microsoft.com/download
2. Execute instalador
3. Reinicie computador
4. Reinicie a aplicação
```

### Problema: "Application is slow"
```
Solução 1: Verificar disco
  - SSD: 100-200 MB/s (OK)
  - HDD: 50-100 MB/s (pode ser lento)

Solução 2: Usar cache
  - Segunda análise = 10x mais rápida
  - Terceira+ = Sempre rápida

Solução 3: Reduza configurações
  - Desabilite áudio (2x mais rápido)
  - Reduza sensibilidade
  - Reduza CPU % (menos comparações paralelas)
```

### Problema: "Out of Memory"
```
Solução:
1. Reduza número de vídeos por análise
2. Feche outras aplicações
3. Reduza CPU % para 50%
```

## 📊 Resultado da Análise

### Dados Exibidos

```
Duplicates Found: 42 grupos
├─ Grupo 1
│  ├─ video1.mp4 (1920x1080, 2 min)
│  ├─ video2.mp4 (1280x720, 2 min)
│  └─ Similitude: 92%
├─ Grupo 2
│  └─ ...
```

### Ações

```
Duplo-clique em vídeo:
└─ Abre visualizador de frames

Clique direito:
├─ Abrir arquivo
├─ Abrir pasta
└─ Copiar caminho
```

## 💡 Dicas de Uso

### Dica 1: Usar Sempre a Mesma Pasta
```
Se processar mesma pasta várias vezes:
- v2.1 reutiliza cache
- Próximas análises muito mais rápidas
- Economiza tempo significativo
```

### Dica 2: Sensibilidade Apropriada
```
Alta:       Se quer duplicatas EXATAS
Média:      Padrão, funciona bem
Abrangente: Se quer encontrar variações (re-encode, etc)
```

### Dica 3: Desabilitar Áudio
```
Se não precisa de comparação de áudio:
1. Desmarque "Comparar Áudio"
2. Análise fica ~2x mais rápida
3. Resultado visual ainda completo
```

### Dica 4: Usar CPU % Estrategicamente
```
Durante o dia:    50% (deixa sistema responsivo)
À noite:          100% (máxima velocidade)
Em laptop:        25% (economiza bateria)
```

## 📝 Logs

### Onde Ver Logs
```
Debug output (se usar IDE):
- Abra: Debug → Windows → Output
- Ou pressione: Ctrl+Alt+O
```

### Informações Úteis em Log
```
✓ Cache hits (quantos vídeos vêm do cache)
✓ Falhas ao processar (vídeos corrompidos)
✓ Tempo total de cada fase
✓ Número de duplicatas encontradas
```

## 🎁 Customizações Avançadas

### Se Quiser Mais Velocidade
```
Edite: VideoDuplicateFinder\MainViewModel.cs, linha ~170
Mude:  GenerateAllAsync(Videos.ToList(), 8, ...);
Para:  GenerateAllAsync(Videos.ToList(), 6, ...);
	   (6 frames em vez de 8 = 25% mais rápido)
Recompile: dotnet build -c Debug
```

### Se Quiser Melhor Qualidade
```
Edite: VideoDuplicateFinder\MainViewModel.cs, linha ~170
Mude:  GenerateAllAsync(Videos.ToList(), 8, ...);
Para:  GenerateAllAsync(Videos.ToList(), 12, ...);
	   (12 frames em vez de 8 = mais preciso, 50% mais lento)
Recompile: dotnet build -c Debug
```

## 🆘 Suporte

Se algo não funciona:

1. **Verifique pré-requisitos**
   ```
   FFmpeg: ffmpeg -version
   .NET:   dotnet --version
   ```

2. **Limpe cache**
   ```
   Delete: %APPDATA%\VideoDuplicateFinder\Cache\*
   Reinicie a aplicação
   ```

3. **Reinicie tudo**
   ```
   1. Feche aplicação
   2. Feche explorador
   3. Reinicie computador
   4. Abra aplicação novamente
   ```

## 📞 Contato

Se tiver dúvidas ou problemas:
- Revise os documentos inclusos
- Consulte RELEASE_NOTES_v2.1.md para detalhes técnicos
- Consulte GUIA_RAPIDO_v2.1.md para uso rápido

---

**Happy Duplicate Finding! 🎉**

Versão: 2.1 (Performance Ultra)
Data: December 21, 2026
Status: Production Ready ✅
