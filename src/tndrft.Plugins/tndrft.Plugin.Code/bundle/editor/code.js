(function () {
  'use strict'

  window.editorPlugins = window.editorPlugins || []
  window.editorPlugins.push({
    pluginId: 'antoniodim.tndrft.code',
    createExtensions: function (sdk) {
      var Node = sdk.Node
      var mergeAttributes = sdk.mergeAttributes

      function createCodeBlockView(props) {
        var currentNode = props.node
        var wrapper = document.createElement('div')
        wrapper.className = 'tndrft-code-block'
        wrapper.dataset.pluginId = 'antoniodim.tndrft.code'
        wrapper.dataset.pluginSurface = 'antoniodim.tndrft.code.code'
        var body = document.createElement('div')
        body.className = 'tndrft-code-block-body'
        var gutter = document.createElement('div')
        gutter.className = 'tndrft-code-block-gutter'
        gutter.setAttribute('aria-hidden', 'true')
        var pre = document.createElement('pre')
        pre.className = 'tndrft-code-block-editor'
        var code = document.createElement('code')
        code.className = 'tndrft-code-block-content'
        pre.append(code)
        body.append(gutter, pre)
        wrapper.append(body)

        function renderLineNumbers() {
          var lineCount = Math.max(1, String(currentNode.textContent || '').replace(/\r\n?/g, '\n').split('\n').length)
          gutter.replaceChildren()
          for (var index = 1; index <= lineCount; index += 1) {
            var line = document.createElement('div')
            line.className = 'tndrft-code-block-line-number'
            line.textContent = String(index)
            gutter.append(line)
          }
        }

        renderLineNumbers()
        return {
          dom: wrapper,
          contentDOM: code,
          update: function (node) {
            if (node.type.name !== 'codeBlock') return false
            currentNode = node
            renderLineNumbers()
            return true
          },
          selectNode: function () { wrapper.classList.add('is-selected') },
          deselectNode: function () { wrapper.classList.remove('is-selected') },
          stopEvent: function (event) { return gutter.contains(event.target) },
          ignoreMutation: function (mutation) { return gutter.contains(mutation.target) }
        }
      }

      return [Node.create({
        name: 'codeBlock',
        group: 'block',
        content: 'text*',
        marks: '',
        code: true,
        defining: true,
        addAttributes: function () {
          return {
            language: {
              default: null,
              parseHTML: function (element) { return element.getAttribute('data-language') },
              renderHTML: function (attributes) {
                return attributes.language ? { 'data-language': String(attributes.language) } : {}
              }
            }
          }
        },
        parseHTML: function () { return [{ tag: 'pre' }] },
        renderHTML: function (context) {
          return ['pre', mergeAttributes(context.HTMLAttributes, {
            'data-role': 'code',
            'data-tndrft-code-block': 'true'
          }), ['code', 0]]
        },
        addNodeView: function () { return createCodeBlockView }
      })]
    }
  })
})()
