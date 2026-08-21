(function () {
  'use strict'

  var pluginId = 'antoniodim.merd.hyperlinks'
  window.merdEditorPlugins = window.merdEditorPlugins || []
  window.merdEditorPlugins.push({
    pluginId: pluginId,
    createExtensions: function (sdk) {
      var Extension = sdk.Extension
      var Plugin = sdk.Plugin
      var PluginKey = sdk.PluginKey
      var key = new PluginKey('merdHyperlinks')

      function markFromElement(view, element) {
        var documentSize = view.state.doc.content.size
        var position
        try {
          position = view.posAtDOM(element, 0)
        } catch (_) {
          return null
        }
        var candidates = [position, position + 1, Math.max(0, position - 1)]
        for (var index = 0; index < candidates.length; index += 1) {
          var candidate = Math.max(0, Math.min(documentSize, candidates[index]))
          var resolved = view.state.doc.resolve(candidate)
          var marks = resolved.marks()
          for (var markIndex = 0; markIndex < marks.length; markIndex += 1) {
            var mark = marks[markIndex]
            if (mark.type.name === 'pluginMark'
              && String(mark.attrs.pluginId || '') === pluginId
              && String(mark.attrs.typeId || '') === 'hyperlink') return mark
          }
          if (resolved.nodeAfter && resolved.nodeAfter.marks) {
            var nodeMarks = resolved.nodeAfter.marks
            for (var nodeMarkIndex = 0; nodeMarkIndex < nodeMarks.length; nodeMarkIndex += 1) {
              var nodeMark = nodeMarks[nodeMarkIndex]
              if (nodeMark.type.name === 'pluginMark'
                && String(nodeMark.attrs.pluginId || '') === pluginId
                && String(nodeMark.attrs.typeId || '') === 'hyperlink') return nodeMark
            }
          }
        }
        return null
      }

      function activate(event, view) {
        if (!event || event.button !== 0) return false
        var target = event.target
        var element = target && typeof target.closest === 'function'
          ? target.closest('span[data-merd-plugin-mark]')
          : null
        if (!element || !view.dom.contains(element)) return false
        var mark = markFromElement(view, element)
        if (!mark) return false

        if (event.preventDefault) event.preventDefault()
        if (event.stopPropagation) event.stopPropagation()
        if (event.stopImmediatePropagation) event.stopImmediatePropagation()
        sdk.send('hyperlinkActivated', {
          annotationId: String(mark.attrs.annotationId || ''),
          data: mark.attrs.data && typeof mark.attrs.data === 'object' ? mark.attrs.data : {},
          pageId: sdk.getDocumentContext().pageId
        })
        return true
      }

      var HyperlinkInteractions = Extension.create({
        name: 'hyperlinkInteractions',
        addProseMirrorPlugins: function () {
          return [new Plugin({
            key: key,
            view: function (view) {
              var onClick = function (event) { activate(event, view) }
              view.dom.addEventListener('click', onClick, true)
              return {
                update: function (nextView) { view = nextView },
                destroy: function () { view.dom.removeEventListener('click', onClick, true) }
              }
            }
          })]
        }
      })

      return [HyperlinkInteractions]
    }
  })
})()
