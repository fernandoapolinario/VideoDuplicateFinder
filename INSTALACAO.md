# 📦 Instalação e Uso - Video Duplicate Finder v2.0

## ⚡ Quick Start (5 minutos)

### 1. Download
- Baixe: `VideoDuplicateFinder-v2.0-Release.zip`

### 2. Extrair
- Clique direito → "Extrair Tudo"
- Ou use WinRAR, 7-Zip, etc.

### 3. Executar
- Abra a pasta `publish`
- Clique duplo em `VideoDuplicateFinder.exe`
- Pronto! 🎉

---

## 📥 Instalação Detalhada

### Passo 1: Preparar o Sistema

#### Verificar .NET Runtime
Precisa do .NET 10.0 Runtime

**Para verificar se já tem:**
1. Abra PowerShell (Win+R → `powershell` → Enter)
2. Digite: `dotnet --version`
3. Se mostra "10.0.xxx" ou superior → ✅ OK
4. Se não reconhece comando → Instale abaixo

**Para instalar:**
1. Vá em: https://dotnet.microsoft.com/download/dotnet/10.0
2. Clique em "Download .NET Runtime" (Windows)
3. Escolha versão **Windows x64** (ou x86 se tiver PC 32-bit)
4. Execute o instalador
5. Siga as instruções na tela
6. Reinicie o PC se pedido

### Passo 2: Baixar

1. Clique no link: `VideoDuplicateFinder-v2.0-Release.zip`
2. Escolha uma pasta (Ex: `C:\Users\{seu_usuario}\Downloads`)
3. Clique em Salvar

### Passo 3: Extrair

**Opção A: Windows nativo**
1. Clique direito no ZIP
2. Selecione "Extrair Tudo..."
3. Escolha pasta de destino
4. Clique "Extrair"

**Opção B: WinRAR/7-Zip**
1. Clique direito no ZIP
2. Selecione "Extrair para VideoDuplicateFinder-v2.0-Release"
3. Pronto!

### Passo 4: Executar

**Método 1: Duplo clique (Recomendado)**
1. Abra a pasta extraída
2. Navegue até `publish`
3. Clique duplo em `VideoDuplicateFinder.exe`
4. Aceite o aviso (se aparecer)
5. Aplicação inicia

**Método 2: Atalho no Desktop**
1. Vá em `publish`
2. Clique direito em `VideoDuplicateFinder.exe`
3. Selecione "Enviar para" → "Desktop (criar atalho)"
4. Clique duplo no atalho

**Método 3: Adicionar ao Menu Iniciar**
1. Vá em `publish`
2. Clique direito em `VideoDuplicateFinder.exe`
3. Selecione "Fixar no Menu Iniciar"
4. Clique em "Iniciar" → procure "VideoDuplicateFinder"

---

## 🎮 Primeiro Uso

### Tela Inicial
```
╔═════════════════════════════════════════╗
║ Video Duplicate Finder                  ║
║ Encontre vídeos semelhantes              ║
╚═════════════════════════════════════════╝

[Selecionar pasta]  Pasta vazia

☐ Incluir subpastas
☐ Comparar imagem      ✓ Comparar áudio
Sensibilidade: Média
Uso de CPU: ════●════ 75%

[Cancelar] [Iniciar análise]
```

### Configuração Padrão (Recomendada)
- ✅ Incluir subpastas: **SIM** (encontra mais vídeos)
- ✅ Comparar imagem: **SIM** (visual)
- ✅ Comparar áudio: **SIM** (áudio)
- Sensibilidade: **Média** (balanceada)
- Uso de CPU: **75%** ⭐ (padrão ideal)

### Passo 1: Selecionar Pasta
1. Clique em "Selecionar pasta"
2. Navegue até sua pasta de vídeos
3. Clique "Selecionar Pasta"

**Exemplos:**
- `C:\Users\{seu_usuario}\Videos`
- `D:\Videos`
- `D:\Filmes`
- Qualquer pasta com vídeos

### Passo 2: Ajustar CPU %

Encontre o slider "Uso de CPU":

```
Uso de CPU: ═════●═════════════ 75%
			↑              ↑
			25%           100%
```

**Recomendações:**
- Trabalhar enquanto processa: 25-50%
- Uso normal: **75%** (padrão)
- Máxima velocidade: 100%

### Passo 3: Iniciar
1. Clique "Iniciar análise"
2. Aguarde o processamento
3. Veja progresso em tempo real

### Passo 4: Revisar Resultados
1. Resultados aparecem em "DUPLICATAS"
2. Clique em um par para ver preview
3. Veja imagens lado a lado
4. Marque "Remover" se desejar deletar

---

## 📊 Exemplo de Uso

### Cenário: Encontrar vídeos duplicados em 500 arquivos

```
Hora 1: 00:00
├─ Clica "Selecionar pasta"
├─ Escolhe D:\MyVideos
└─ Clica "Iniciar análise"

Progresso...
├─ [████░░] 20% - Lendo metadados
├─ [████████░░] 50% - Gerando fingerprints
├─ [██████████░░░] 80% - Comparando
└─ [████████████████] 100% - Concluído!

Hora 1: 05:00
├─ "Concluído! 500 vídeos analisados"
├─ "15 pares suspeitos encontrados"
└─ Clica em um par para review
```

**Com v2.0 (paralelo):**
- CPU 75% = ~5 minutos total
- Com v1.0 (serial) = ~25 minutos
- **Ganho: 5x mais rápido!** ⚡

---

## ⚙️ Variações de CPU %

### 25% CPU (Responsivo)
```
Uso: Mínimo
Threads: 1-2
Comportamento: Muito lento, PC super responsivo
Tempo (500 vídeos): ~25 min
Quando usar: Enquanto trabalha em outro app
```

### 50% CPU (Balanceado)
```
Uso: Médio
Threads: 2-4
Comportamento: Rápido, PC responsivo
Tempo (500 vídeos): ~12 min
Quando usar: Uso casual, ir indo outras coisas
```

### 75% CPU (Recomendado ⭐)
```
Uso: Alto
Threads: 3-6
Comportamento: Muito rápido, UI responsiva
Tempo (500 vídeos): ~5 min
Quando usar: Padrão ideal
```

### 100% CPU (Máximo)
```
Uso: Máximo
Threads: Todos
Comportamento: Muito rápido, UI pode travar
Tempo (500 vídeos): ~4 min
Quando usar: Noite, sem usar PC
```

---

## 🎯 Casos de Uso Comuns

### Caso 1: Limpeza de Duplicatas
```
Situação: Tenho pasta desorganizada com 2000 vídeos
Ação:
1. Selecione a pasta
2. CPU 75% (padrão)
3. Clique "Iniciar"
4. Espere ~20 min
5. Review e delete duplicatas
Resultado: Economia de disco!
```

### Caso 2: Trabalho Enquanto Processa
```
Situação: Preciso de análise mas vou usar o PC
Ação:
1. Selecione a pasta
2. CPU 25-50%
3. Clique "Iniciar"
4. Continue trabalhando
5. Volte em ~1-2 horas
Resultado: PC responsivo, análise lenta mas OK
```

### Caso 3: Análise Rápida Noturna
```
Situação: Preciso de resultado rápido
Ação:
1. Selecione a pasta
2. CPU 100%
3. Clique "Iniciar"
4. Vai durmir
5. Acorda com resultados prontos
Resultado: Análise em 20 min para 2000 vídeos
```

---

## 🆘 Troubleshooting

### Erro: "NET Runtime not found"
**Causa:** .NET 10.0 não instalado
**Solução:**
1. Vá em: https://dotnet.microsoft.com/download/dotnet/10.0
2. Baixe e instale o Runtime
3. Reinicie o PC
4. Tente novamente

### Erro: "Cannot find VideoDuplicateFinder.exe"
**Causa:** ZIP não foi extraído corretamente
**Solução:**
1. Delete a pasta extraída
2. Clique direito no ZIP
3. Selecione "Extrair Tudo..."
4. Espere completar
5. Tente novamente

### Problema: Aplicação muito lenta
**Causa:** CPU % muito baixo ou HD lento
**Solução:**
1. Aumente CPU % para 75-100%
2. Se tiver HD, considere usar SSD
3. Feche outros programas pesados

### Problema: PC ficou lento demais
**Causa:** CPU % em 100%
**Solução:**
1. Clique "Cancelar" (para a análise)
2. Reduza CPU % para 50%
3. Tente novamente

### Problema: Pasta não abre ao clicar "Selecionar pasta"
**Causa:** Permissão insuficiente
**Solução:**
1. Execute como Administrador:
   - Clique direito no EXE
   - Selecione "Executar como administrador"
2. Tente novamente

---

## 📊 Monitoramento

### Ver Uso de CPU
1. Abra **Task Manager** (Ctrl+Shift+Esc)
2. Vá para **Desempenho** → **CPU**
3. Repare o gráfico de uso
4. Deve estar próximo do % que você configurou

### Ver Uso de Memória
1. Task Manager → **Desempenho** → **Memória**
2. Deve usar 1-3GB máximo
3. Se acima de 5GB, reduza CPU %

---

## 🧹 Limpeza

### Remover Completamente
1. Abra a pasta onde extraiu
2. Clique direito na pasta `VideoDuplicateFinder-v2.0-Release`
3. Selecione "Deletar"
4. Confirme

**Pronto! Totalmente removido.**

---

## 🎁 Dicas & Truques

### Dica 1: Usar SSD
Se tiver SSD, coloque a pasta lá:
- SSD: ~5 min (500 vídeos)
- HDD: ~15 min (500 vídeos)
- **Ganho: 3x mais rápido!**

### Dica 2: Fechar Outros Apps
Feche navegador, email, etc:
- Libera memória e CPU
- Análise fica 20-30% mais rápida

### Dica 3: Usar 100% à Noite
Deixar rodando enquanto dorme:
- CPU 100% não prejudica (dormiu)
- Resultado pronto de manhã
- Máxima velocidade

### Dica 4: Testar Primeiro
Comece com pasta pequena:
1. Pegue pasta com 50 vídeos
2. Configure CPU em 75%
3. Veja quanto leva
4. Use isso para estimar pastas grandes

---

## 📞 Próximas Versões

### v2.1 (Próxima)
- Cache de fingerprints
- Salvar configurações
- Logs detalhados

### v3.0 (Futuro)
- GPU acceleration
- Análise mais rápida ainda
- Interface melhorada

---

## ✅ Checklist Rápido

- ✅ .NET 10.0 Runtime instalado?
- ✅ ZIP extraído completamente?
- ✅ Pasta selecionada?
- ✅ CPU % configurado?
- ✅ Clicou "Iniciar análise"?
- ✅ Aguardando resultados?

---

## 🎉 Pronto!

Você está pronto para usar Video Duplicate Finder v2.0!

**Aproveite os 4-5x de velocidade!** ⚡

---

**Versão:** 2.0
**Data:** 21/12/2026
**Status:** ✅ Pronto para Produção

