(function () {
  'use strict'

  window.editorPlugins = window.editorPlugins || []
  window.editorPlugins.push({
    pluginId: 'antoniodim.tndrft.math',
    createExtensions: function (sdk) {
      var Node = sdk.Node
      var mergeAttributes = sdk.mergeAttributes
      var nodeInputRule = sdk.nodeInputRule
      var katex = sdk.katex
      var nodeView = sdk.nodeView

      function createInlineMathView(props) {
        var currentNode = props.node
        var wrapper = document.createElement('span')
        wrapper.className = 'tndrft-inline-math'
        wrapper.setAttribute('contenteditable', 'false')

        function editFormula() {
          var value = window.prompt('Inline LaTeX:', String(currentNode.attrs.latex || ''))
          if (value !== null && value.trim()) nodeView.updateAttributes(props, { latex: value.trim() })
        }

        function render() {
          var selected = wrapper.classList.contains('is-selected')
          wrapper.className = 'tndrft-inline-math'
          if (selected) wrapper.classList.add('is-selected')
          wrapper.title = 'Double-click to edit inline formula'
          wrapper.replaceChildren()
          wrapper.removeAttribute('data-editor-print-error')
          try {
            katex.render(String(currentNode.attrs.latex || ''), wrapper, {
              displayMode: false,
              throwOnError: true,
              strict: 'warn'
            })
          } catch (error) {
            wrapper.dataset.editorPrintError = ''
            wrapper.classList.add('tndrft-inline-math-error')
            wrapper.textContent = String(currentNode.attrs.latex || '') || 'Invalid formula'
            wrapper.title = error instanceof Error ? error.message : String(error)
          }
        }

        wrapper.addEventListener('pointerdown', function (event) {
          event.stopPropagation()
          nodeView.run('Select inline formula', function () { nodeView.select(props) })
        })
        wrapper.addEventListener('dblclick', function (event) {
          event.preventDefault()
          event.stopPropagation()
          nodeView.run('Edit inline formula', editFormula)
        })
        render()

        return {
          dom: wrapper,
          update: function (node) {
            if (node.type.name !== 'inlineMath') return false
            currentNode = node
            render()
            return true
          },
          selectNode: function () { wrapper.classList.add('is-selected') },
          deselectNode: function () { wrapper.classList.remove('is-selected') },
          ignoreMutation: function () { return true }
        }
      }

      var InlineMath = Node.create({
        name: 'inlineMath',
        group: 'inline',
        inline: true,
        atom: true,
        selectable: true,
        addAttributes: function () {
          return {
            latex: {
              default: '',
              parseHTML: function (element) { return element.getAttribute('data-latex') || '' },
              renderHTML: function (attributes) { return { 'data-latex': String(attributes.latex || '') } }
            }
          }
        },
        parseHTML: function () { return [{ tag: 'span[data-tndrft-inline-math]' }] },
        renderHTML: function (context) {
          return ['span', mergeAttributes(context.HTMLAttributes, {
            'data-tndrft-inline-math': 'true',
            'contenteditable': 'false'
          })]
        },
        addNodeView: function () { return createInlineMathView },
        addInputRules: function () {
          return [nodeInputRule({
            find: /(?<![$\\])\$[^$\n]+\$$/,
            type: this.type,
            getAttributes: function (match) {
              return { latex: match[0].slice(1, -1).trim() }
            }
          })]
        }
      })

      function createMathView(props) {
        var currentNode = props.node
        var wrapper = document.createElement('div')
        wrapper.className = 'tndrft-node tndrft-math'
        var toolbar = document.createElement('div')
        toolbar.className = 'tndrft-node-toolbar'
        var edit = document.createElement('button')
        edit.type = 'button'
        edit.textContent = 'Edit formula'
        edit.title = 'Edit LaTeX formula'
        var remove = document.createElement('button')
        remove.type = 'button'
        remove.textContent = 'Remove'
        remove.className = 'danger'
        remove.title = 'Remove formula'
        var output = document.createElement('div')
        output.className = 'tndrft-math-output'
        var caption = document.createElement('figcaption')
        var editCaption = document.createElement('button')
        editCaption.type = 'button'
        editCaption.textContent = 'Caption'
        editCaption.title = 'Edit formula caption'
        toolbar.append(edit, editCaption, remove)
        wrapper.append(toolbar, output, caption)

        function editFormula() {
          var value = window.prompt('LaTeX formula:', String(currentNode.attrs.latex || ''))
          if (value !== null) nodeView.updateAttributes(props, { latex: value })
        }

        function render() {
          output.className = 'tndrft-math-output'
          output.removeAttribute('data-editor-print-error')
          try {
            katex.render(String(currentNode.attrs.latex || ''), output, {
              displayMode: currentNode.attrs.displayMode !== false,
              throwOnError: true,
              strict: 'warn'
            })
          } catch (error) {
            output.dataset.editorPrintError = ''
            output.className = 'tndrft-math-output tndrft-math-error'
            output.textContent = 'Invalid LaTeX\n' + String(currentNode.attrs.latex || '') + '\n\n' +
              (error instanceof Error ? error.message : String(error))
          }
          var captionText = String(currentNode.attrs.caption || '')
          caption.textContent = captionText
          caption.hidden = !captionText
        }

        wrapper.addEventListener('pointerdown', function (event) {
          if (toolbar.contains(event.target)) return
          nodeView.run('Select formula', function () { nodeView.select(props) })
        })
        edit.addEventListener('click', function () { nodeView.run('Edit formula', editFormula) })
        editCaption.addEventListener('click', function () {
          nodeView.run('Edit formula caption', function () {
            var value = window.prompt('Formula caption:', String(currentNode.attrs.caption || ''))
            if (value !== null) nodeView.updateAttributes(props, { caption: value })
          })
        })
        remove.addEventListener('click', function () {
          nodeView.run('Remove formula', function () { nodeView.remove(props) })
        })
        output.addEventListener('dblclick', function () { nodeView.run('Edit formula', editFormula) })
        render()

        return {
          dom: wrapper,
          update: function (node) {
            if (node.type.name !== 'mathBlock') return false
            currentNode = node
            render()
            return true
          },
          selectNode: function () { wrapper.classList.add('is-selected') },
          deselectNode: function () { wrapper.classList.remove('is-selected') },
          stopEvent: function (event) { return toolbar.contains(event.target) }
        }
      }

      var MathBlock = Node.create({
        name: 'mathBlock',
        group: 'block',
        atom: true,
        selectable: true,
        draggable: true,
        addAttributes: function () {
          return {
            latex: { default: '' },
            displayMode: { default: true },
            align: { default: 'center' },
            caption: { default: null }
          }
        },
        parseHTML: function () { return [{ tag: 'div[data-tndrft-math]' }] },
        renderHTML: function (context) {
          return ['div', mergeAttributes(context.HTMLAttributes, { 'data-tndrft-math': 'true' })]
        },
        addNodeView: function () { return createMathView },
        addInputRules: function () {
          return [nodeInputRule({
            find: /\$\$([^$]+)\$\$/,
            type: this.type,
            getAttributes: function (match) { return { latex: (match[1] || '').trim() } }
          })]
        }
      })

      return [InlineMath, MathBlock]
    }
  })
})()
