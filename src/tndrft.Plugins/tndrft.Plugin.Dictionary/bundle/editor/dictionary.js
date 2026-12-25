(function () {
  'use strict'

  window.editorPlugins = window.editorPlugins || []
  window.editorPlugins.push({
    pluginId: 'antoniodim.tndrft.dictionary',
    createExtensions: function (sdk) {
      var Node = sdk.Node
      var Extension = sdk.Extension
      var Plugin = sdk.Plugin
      var PluginKey = sdk.PluginKey
      var Decoration = sdk.Decoration
      var DecorationSet = sdk.DecorationSet
      var mergeAttributes = sdk.mergeAttributes
      var nodeView = sdk.nodeView
      var dictionaryEntries = []
      var entriesByKey = new Map()
      var matchers = []
      var highlightingEnabled = true
      var highlightLimitReached = false
      var MAX_HIGHLIGHT_TERMS = 5000
      var MAX_PAGE_DECORATIONS = 10000
      var editorView = null
      var pendingFocusBlockId = null
      var syncTimer

      function normalizeKey(value) {
        return String(value || '').trim().replace(/\s+/g, ' ').normalize('NFKC').toUpperCase()
      }

      function createDefinitionView(props) {
        var currentNode = props.node
        var wrapper = document.createElement('section')
        wrapper.className = 'tndrft-definition'
        wrapper.dataset.pluginId = 'antoniodim.tndrft.dictionary'
        wrapper.dataset.pluginSurface = 'antoniodim.tndrft.dictionary.dictionary'
        wrapper.dataset.tndrftDefinition = 'true'
        var header = document.createElement('header')
        header.className = 'tndrft-definition-header'
        header.contentEditable = 'false'
        var title = document.createElement('strong')
        title.className = 'tndrft-definition-title'
        var actions = document.createElement('span')
        actions.className = 'tndrft-definition-actions'
        actions.dataset.editorInteractive = ''
        var rename = document.createElement('button')
        rename.type = 'button'
        rename.textContent = 'Rename'
        rename.title = 'Rename dictionary entry'
        var remove = document.createElement('button')
        remove.type = 'button'
        remove.textContent = 'Remove'
        remove.className = 'danger'
        remove.title = 'Remove dictionary entry'
        var content = document.createElement('div')
        content.className = 'tndrft-definition-body'
        actions.append(rename, remove)
        header.append(title, actions)
        wrapper.append(header, content)

        function renameDefinition() {
          var value = window.prompt('Dictionary term:', String(currentNode.attrs.term || ''))
          var term = value === null ? '' : value.trim().replace(/\s+/g, ' ')
          if (!term) return
          if (term.length > 160) {
            window.alert('Dictionary terms can contain at most 160 characters.')
            return
          }

          var currentId = String(currentNode.attrs.blockId || '')
          var normalized = normalizeKey(term)
          var duplicate = dictionaryEntries.some(function (entry) {
            return entry.blockId !== currentId && normalizeKey(entry.term) === normalized
          })
          if (!duplicate) {
            props.editor.state.doc.descendants(function (node) {
              if (node.type.name !== 'definitionBlock') return !duplicate
              var blockId = String(node.attrs.blockId || '')
              var candidate = normalizeKey(String(node.attrs.term || ''))
              if (blockId !== currentId && candidate === normalized) duplicate = true
              return !duplicate
            })
          }
          if (duplicate) {
            window.alert('The dictionary already contains “' + term + '”.')
            return
          }
          nodeView.updateAttributes(props, { term: term })
        }

        function render() {
          var term = String(currentNode.attrs.term || '').trim()
          title.textContent = term || 'Definition'
          wrapper.dataset.term = term || 'Definition'
        }

        rename.addEventListener('click', function () { nodeView.run('Rename dictionary entry', renameDefinition) })
        title.addEventListener('dblclick', function () { nodeView.run('Rename dictionary entry', renameDefinition) })
        remove.addEventListener('click', function () {
          nodeView.run('Remove dictionary entry', function () { nodeView.remove(props) })
        })
        render()
        return {
          dom: wrapper,
          contentDOM: content,
          update: function (node) {
            if (node.type.name !== 'definitionBlock') return false
            currentNode = node
            render()
            return true
          },
          selectNode: function () { wrapper.classList.add('is-selected') },
          deselectNode: function () { wrapper.classList.remove('is-selected') },
          stopEvent: function (event) { return header.contains(event.target) },
          ignoreMutation: function (mutation) { return header.contains(mutation.target) }
        }
      }

      var DefinitionBlock = Node.create({
        name: 'definitionBlock',
        group: 'block',
        content: 'block+',
        defining: true,
        isolating: true,
        selectable: true,
        addAttributes: function () {
          return {
            term: {
              default: 'Definition',
              parseHTML: function (element) { return element.getAttribute('data-term') || 'Definition' },
              renderHTML: function (attributes) { return { 'data-term': String(attributes.term || 'Definition') } }
            }
          }
        },
        parseHTML: function () { return [{ tag: 'section[data-tndrft-definition]' }] },
        renderHTML: function (context) {
          return ['section', mergeAttributes(context.HTMLAttributes, {
            'data-tndrft-definition': 'true',
            'data-plugin-id': 'antoniodim.tndrft.dictionary',
            'data-plugin-surface': 'antoniodim.tndrft.dictionary.dictionary'
          }), 0]
        },
        addNodeView: function () { return createDefinitionView }
      })

      if (sdk.renderMode === 'print') return [DefinitionBlock]

      var dictionaryPluginKey = new PluginKey('tndrftDictionaryReferences')

      function containingDefinitionId(doc, position) {
        var safePosition = Math.max(0, Math.min(position + 1, doc.content.size))
        var resolved = doc.resolve(safePosition)
        for (var depth = resolved.depth; depth > 0; depth -= 1) {
          var node = resolved.node(depth)
          if (node.type.name === 'definitionBlock') return String(node.attrs.blockId || '') || null
        }
        return null
      }

      function mapTextOffset(segments, offset, end) {
        for (var index = 0; index < segments.length; index += 1) {
          var segment = segments[index]
          var isLast = index === segments.length - 1
          if (offset >= segment.textStart && (offset < segment.textEnd || (isLast && offset === segment.textEnd))) {
            return segment.documentStart + Math.max(0, Math.min(offset - segment.textStart, segment.textEnd - segment.textStart))
          }
          if (end && offset === segment.textStart && index > 0) {
            var previous = segments[index - 1]
            return previous.documentStart + (previous.textEnd - previous.textStart)
          }
        }
        return null
      }

      function escapeExpression(value) {
        return value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
      }

      function compileMatchers(entries) {
        dictionaryEntries = entries
        entriesByKey = new Map(entries.map(function (entry) { return [normalizeKey(entry.term), entry] }))
        matchers = []
        highlightingEnabled = entries.length <= MAX_HIGHLIGHT_TERMS
        highlightLimitReached = false
        window.dispatchEvent(new CustomEvent('tndrft:dictionary-highlight-status', {
          detail: { enabled: highlightingEnabled, reason: highlightingEnabled ? null : 'too-many-terms' }
        }))
        if (!highlightingEnabled) return
        var alternatives = entries
          .filter(function (entry) { return entry.blockId && entry.term.trim() })
          .sort(function (left, right) { return right.term.length - left.term.length })
          .map(function (entry) { return entry.term.trim().split(/\s+/).map(escapeExpression).join('\\s+') })
        var chunk = []
        var chunkLength = 0
        function flush() {
          if (!chunk.length) return
          matchers.push(new RegExp('(?<![\\p{L}\\p{N}_])(?:' + chunk.join('|') + ')(?![\\p{L}\\p{N}_])', 'giu'))
          chunk = []
          chunkLength = 0
        }
        alternatives.forEach(function (alternative) {
          var addedLength = alternative.length + (chunk.length ? 1 : 0)
          if (chunk.length >= 200 || (chunk.length && chunkLength + addedLength > 12000)) flush()
          chunk.push(alternative)
          chunkLength += addedLength
        })
        flush()
      }

      function collectTextblocks(doc, ranges) {
        var result = []
        var seen = new Set()
        var rangeIndex = 0
        var add = function (node, position) {
          if (!node.isTextblock || seen.has(position)) return
          var from = position + 1
          var to = from + node.content.size
          if (ranges) {
            while (rangeIndex < ranges.length && ranges[rangeIndex].to < from) rangeIndex++
            var range = ranges[rangeIndex]
            if (!range || range.from > to) return
          }
          seen.add(position)
          result.push({ node: node, position: position, from: from, to: to })
        }
        if (!ranges) {
          doc.descendants(function (node, position) {
            add(node, position)
            return !node.isTextblock
          })
        } else {
          if (!ranges.length) return result
          doc.nodesBetween(ranges[0].from, ranges[ranges.length - 1].to, function (node, position) {
            add(node, position)
            return !node.isTextblock
          })
        }
        return result
      }

      function scanTextblocks(doc, textblocks, maximum) {
        var decorations = []
        textblocks.some(function (textblock) {
          var node = textblock.node
          var position = textblock.position
          var containingDefinition = containingDefinitionId(doc, position)
          var text = ''
          var segments = []
          node.descendants(function (child, relativePosition) {
            if (child.isText && child.text) {
              var start = text.length
              text += child.text
              segments.push({ textStart: start, textEnd: text.length, documentStart: position + 1 + relativePosition })
            } else if (child.type.name === 'hardBreak') {
              text += '\n'
            }
            return true
          })
          if (!text || !segments.length) return false
          var candidates = []
          matchers.forEach(function (matcher) {
            matcher.lastIndex = 0
            var match
            while ((match = matcher.exec(text)) !== null) {
              var start = match.index
              var end = start + match[0].length
              var entry = entriesByKey.get(normalizeKey(match[0]))
              if (entry && entry.blockId !== containingDefinition) candidates.push({ start: start, end: end, entry: entry })
            }
          })
          candidates.sort(function (left, right) {
            return left.start - right.start || (right.end - right.start) - (left.end - left.start)
          })
          var occupiedUntil = -1
          candidates.forEach(function (candidate) {
            if (decorations.length >= maximum) return
            if (candidate.start < occupiedUntil) return
            var from = mapTextOffset(segments, candidate.start, false)
            var to = mapTextOffset(segments, candidate.end, true)
            if (from === null || to === null || to <= from) return
            occupiedUntil = candidate.end
            decorations.push(Decoration.inline(from, to, {
              class: 'dictionary-reference',
              'data-plugin-id': 'antoniodim.tndrft.dictionary',
              'data-plugin-surface': 'antoniodim.tndrft.dictionary.dictionary',
              'data-dictionary-entry-id': candidate.entry.blockId,
              title: 'Open dictionary entry: ' + candidate.entry.term
            }))
            if (decorations.length >= maximum) return
          })
          return decorations.length >= maximum
        })
        return decorations
      }

      function reportDecorationLimit(reached) {
        if (highlightLimitReached === reached) return
        highlightLimitReached = reached
        window.dispatchEvent(new CustomEvent('tndrft:dictionary-highlight-status', {
          detail: { enabled: highlightingEnabled, reason: reached ? 'too-many-occurrences' : null }
        }))
      }

      function buildDecorations(doc) {
        if (!highlightingEnabled || !matchers.length) return DecorationSet.empty
        var decorations = scanTextblocks(doc, collectTextblocks(doc), MAX_PAGE_DECORATIONS)
        reportDecorationLimit(decorations.length >= MAX_PAGE_DECORATIONS)
        return DecorationSet.create(doc, decorations)
      }

      function changedRanges(transaction) {
        var ranges = []
        transaction.mapping.maps.forEach(function (stepMap) {
          stepMap.forEach(function (_, __, newStart, newEnd) {
            ranges.push({
              from: Math.max(0, transaction.mapping.map(newStart, -1) - 1),
              to: Math.min(transaction.doc.content.size, transaction.mapping.map(newEnd, 1) + 1)
            })
          })
        })
        return mergeRanges(ranges)
      }

      function mergeRanges(ranges) {
        if (!ranges.length) return []
        var sorted = ranges
          .map(function (range) {
            var from = Math.min(range.from, range.to)
            var to = Math.max(range.from, range.to)
            return { from: from, to: to }
          })
          .sort(function (left, right) { return left.from - right.from || left.to - right.to })
        var merged = [sorted[0]]
        for (var index = 1; index < sorted.length; index++) {
          var current = sorted[index]
          var previous = merged[merged.length - 1]
          if (current.from <= previous.to + 1) {
            previous.to = Math.max(previous.to, current.to)
          } else {
            merged.push(current)
          }
        }
        return merged
      }

      function updateChangedDecorations(transaction, current) {
        if (!highlightingEnabled || !matchers.length) return DecorationSet.empty
        var mapped = current.map(transaction.mapping, transaction.doc)
        var textblocks = collectTextblocks(transaction.doc, changedRanges(transaction))
        if (!textblocks.length) return mapped
        var removed = []
        textblocks.forEach(function (block) {
          removed = removed.concat(mapped.find(block.from, block.to))
        })
        var next = mapped.remove(removed)
        var available = Math.max(0, MAX_PAGE_DECORATIONS - next.find().length)
        var added = scanTextblocks(transaction.doc, textblocks, available)
        reportDecorationLimit(available === 0 || added.length >= available)
        return added.length ? next.add(transaction.doc, added) : next
      }

      function parseEntries(data) {
        var rawEntries = data && Array.isArray(data.entries) ? data.entries : []
        var entries = []
        var keys = new Set()
        rawEntries.forEach(function (item) {
          if (!item || typeof item !== 'object') return
          var blockId = typeof item.blockId === 'string' ? item.blockId : ''
          var term = typeof item.term === 'string' ? item.term.trim().replace(/\s+/g, ' ') : ''
          var key = normalizeKey(term)
          if (!blockId || !term || keys.has(key)) return
          keys.add(key)
          entries.push({ blockId: blockId, term: term })
        })
        return entries
      }

      function applyEntries(data) {
        compileMatchers(parseEntries(data))
        if (editorView) {
          editorView.dispatch(editorView.state.tr.setMeta(dictionaryPluginKey, { rebuild: true }))
        }
      }

      function hasDefinitionInRange(doc, range) {
        var found = false
        var from = Math.max(0, Math.min(range.from, doc.content.size))
        var to = Math.max(from, Math.min(range.to, doc.content.size))
        doc.nodesBetween(from, to, function (node) {
          if (node.type.name === 'definitionBlock') {
            found = true
            return false
          }
          return !found
        })
        return found
      }

      function definitionsChanged(transaction) {
        if (!transaction.docChanged) return false
        var ranges = changedRanges(transaction)
        return ranges.some(function (range) {
          return containingDefinitionId(transaction.before, range.from)
            || containingDefinitionId(transaction.doc, range.from)
            || hasDefinitionInRange(transaction.before, range)
            || hasDefinitionInRange(transaction.doc, range)
        })
      }

      function focusDefinition(blockId) {
        if (!editorView || !blockId) return
        var position = null
        editorView.state.doc.descendants(function (node, currentPosition) {
          if (node.type.name === 'definitionBlock' && String(node.attrs.blockId || '') === blockId) {
            position = currentPosition
            return false
          }
          return position === null
        })
        if (position !== null) {
          var transaction = editorView.state.tr.setSelection(sdk.NodeSelection.create(editorView.state.doc, position))
          editorView.dispatch(transaction.scrollIntoView())
          editorView.focus()
        }
      }

      function focusDefinitionWhenReady(blockId, pageId) {
        if (!blockId) return
        pendingFocusBlockId = { blockId: blockId, pageId: pageId || '' }
        var context = sdk.getDocumentContext()
        if (editorView && (!pageId || String(context.pageId || '') === pageId)) {
          focusDefinition(blockId)
          pendingFocusBlockId = null
        }
      }

      function activateReference(event) {
        var target = event && event.target
        var reference = target && typeof target.closest === 'function'
          ? target.closest('.dictionary-reference')
          : null
        if (!reference && event && typeof event.composedPath === 'function') {
          reference = event.composedPath().find(function (item) {
            return item && item.classList && item.classList.contains('dictionary-reference')
          })
        }
        var blockId = reference && reference.dataset.dictionaryEntryId
        if (!blockId) return false
        if (event.preventDefault) event.preventDefault()
        if (event.stopPropagation) event.stopPropagation()
        sdk.send('entryActivated', {
          blockId: blockId,
          pageId: sdk.getDocumentContext().pageId
        })
        return true
      }

      function activateReferenceFromDom(event) {
        if (activateReference(event)) {
          event.stopImmediatePropagation()
        }
      }

      function sendDefinitions() {
        if (!editorView) return
        var definitions = []
        editorView.state.doc.descendants(function (node) {
          if (node.type.name !== 'definitionBlock') return true
          var term = String(node.attrs.term || '').trim()
          var blockId = String(node.attrs.blockId || '').trim()
          if (term && blockId) {
            definitions.push({
              blockId: blockId,
              term: term,
              content: node.textBetween(0, node.content.size, '\n', '\n').trim()
            })
          }
          return false
        })
        var context = sdk.getDocumentContext()
        sdk.send('definitionsChanged', { pageId: context.pageId, definitions: definitions })
      }

      function scheduleDefinitions() {
        if (syncTimer !== undefined) window.clearTimeout(syncTimer)
        syncTimer = window.setTimeout(function () {
          syncTimer = undefined
          sendDefinitions()
        }, 180)
      }

      window.addEventListener('tndrft:plugin-message', function (event) {
        var detail = event.detail || {}
        if (detail.pluginId !== 'antoniodim.tndrft.dictionary') return
        if (detail.messageType === 'setEntries') applyEntries(detail.data || {})
        if (detail.messageType === 'focusDefinition') {
          var focusData = detail.data || {}
          focusDefinitionWhenReady(String(focusData.blockId || ''), String(focusData.pageId || ''))
        }
      })
      window.addEventListener('tndrft:document-loaded', function () {
        sdk.send('entriesRequested', { pageId: sdk.getDocumentContext().pageId })
        sendDefinitions()
        if (pendingFocusBlockId) {
          var pending = pendingFocusBlockId
          var context = sdk.getDocumentContext()
          if (!pending.pageId || String(context.pageId || '') === pending.pageId) {
            pendingFocusBlockId = null
            focusDefinition(pending.blockId)
          }
        }
      })
      window.addEventListener('tndrft:snapshot-requested', function () {
        sendDefinitions()
      })

      var DictionaryReferences = Extension.create({
        name: 'dictionaryReferences',
        addProseMirrorPlugins: function () {
          return [new Plugin({
            key: dictionaryPluginKey,
            state: {
              init: function (_, state) {
                return { decorations: buildDecorations(state.doc), definitionsDirty: true }
              },
              apply: function (transaction, current) {
                var meta = transaction.getMeta(dictionaryPluginKey)
                if (meta && meta.rebuild) {
                  return { decorations: buildDecorations(transaction.doc), definitionsDirty: true }
                }
                if (meta && meta.definitionsPublished) {
                  return { decorations: current.decorations, definitionsDirty: false }
                }
                if (!transaction.docChanged) return current
                return {
                  decorations: updateChangedDecorations(transaction, current.decorations),
                  definitionsDirty: current.definitionsDirty || definitionsChanged(transaction),
                }
              }
            },
            props: {
              decorations: function (state) {
                var pluginState = dictionaryPluginKey.getState(state)
                return pluginState ? pluginState.decorations : DecorationSet.empty
              }
            },
            view: function (view) {
              editorView = view
              view.dom.addEventListener('click', activateReferenceFromDom, true)
              scheduleDefinitions()
              return {
                update: function (nextView, previousState) {
                  editorView = nextView
                  if (nextView.state.doc.eq(previousState.doc)) return
                  var pluginState = dictionaryPluginKey.getState(nextView.state)
                  if (!pluginState || !pluginState.definitionsDirty) return
                  scheduleDefinitions()
                  nextView.dispatch(nextView.state.tr.setMeta(dictionaryPluginKey, { definitionsPublished: true }))
                },
                destroy: function () {
                  view.dom.removeEventListener('click', activateReferenceFromDom, true)
                  editorView = null
                  if (syncTimer !== undefined) window.clearTimeout(syncTimer)
                }
              }
            }
          })]
        }
      })

      return [DefinitionBlock, DictionaryReferences]
    }
  })
})()
