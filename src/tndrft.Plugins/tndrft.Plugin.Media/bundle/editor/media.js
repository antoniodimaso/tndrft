(function () {
  'use strict'

  window.editorPlugins = window.editorPlugins || []
  window.editorPlugins.push({
    pluginId: 'antoniodim.tndrft.media',
    createExtensions: function (sdk) {
      var Node = sdk.Node
      var mergeAttributes = sdk.mergeAttributes
      var nodeView = sdk.nodeView

      function positiveNumber(value, fallback) {
        var parsed = typeof value === 'number' ? value : Number(value)
        return Number.isFinite(parsed) && parsed > 0 ? parsed : fallback
      }

      function nonNegativeNumber(value, fallback) {
        var parsed = typeof value === 'number' ? value : Number(value)
        return Number.isFinite(parsed) && parsed >= 0 ? parsed : (fallback || 0)
      }

      function alignment(value) {
        return value === 'left' || value === 'right' || value === 'stretch' ? value : 'center'
      }

      function numberInput(name, min, max, value) {
        var label = document.createElement('label')
        label.textContent = name + ' '
        var input = document.createElement('input')
        input.type = 'number'
        input.min = String(min)
        input.max = String(max)
        input.step = '1'
        input.value = String(value)
        label.append(input)
        return { label: label, input: input }
      }

      function createImageView(props) {
        var currentNode = props.node
        var figure = document.createElement('figure')
        figure.className = 'tndrft-node tndrft-image'
        var toolbar = document.createElement('div')
        toolbar.className = 'tndrft-node-toolbar'
        var image = document.createElement('img')
        image.draggable = false
        var missing = document.createElement('div')
        missing.className = 'missing'
        missing.textContent = 'Image asset is unavailable'
        var caption = document.createElement('figcaption')
        var widthInput = numberInput('W', 20, 190, Number(currentNode.attrs.widthMm || 120))
        var heightInput = numberInput('H', 10, 260, Number(currentNode.attrs.heightMm || 80))
        var alignmentInput = document.createElement('select')
        alignmentInput.setAttribute('aria-label', 'Image alignment')
        alignmentInput.title = 'Image alignment'
        ;['left', 'center', 'right'].forEach(function (value) {
          var option = document.createElement('option')
          option.value = value
          option.textContent = value.charAt(0).toUpperCase() + value.slice(1)
          alignmentInput.append(option)
        })
        var editCaption = document.createElement('button')
        editCaption.type = 'button'
        editCaption.textContent = 'Caption'
        editCaption.title = 'Edit image caption'
        var remove = document.createElement('button')
        remove.type = 'button'
        remove.textContent = 'Remove'
        remove.className = 'danger'
        remove.title = 'Remove image'
        toolbar.append(widthInput.label, heightInput.label, alignmentInput, editCaption, remove)
        figure.append(toolbar, image, missing, caption)

        function render() {
          var attrs = currentNode.attrs
          var source = sdk.getAssetSource(String(attrs.assetId || ''))
          var align = alignment(attrs.align)
          figure.dataset.align = align
          figure.style.width = align === 'stretch' ? '100%' : ''
          image.style.width = positiveNumber(attrs.widthMm, 120) + 'mm'
          image.style.height = positiveNumber(attrs.heightMm, 80) + 'mm'
          image.style.objectFit = attrs.preserveAspectRatio === false ? 'fill' : 'contain'
          image.alt = String(attrs.alt || '')
          image.hidden = !source
          missing.hidden = Boolean(source)
          if (source && image.src !== source) image.src = source
          var captionText = String(attrs.caption || '')
          caption.textContent = captionText
          caption.hidden = !captionText
          widthInput.input.value = String(positiveNumber(attrs.widthMm, 120))
          heightInput.input.value = String(positiveNumber(attrs.heightMm, 80))
          alignmentInput.value = align
        }

        function commitSize() {
          nodeView.updateAttributes(props, {
            widthMm: positiveNumber(widthInput.input.value, 120),
            heightMm: positiveNumber(heightInput.input.value, 80)
          })
        }

        figure.addEventListener('pointerdown', function (event) {
          if (toolbar.contains(event.target)) return
          nodeView.run('Select image', function () { nodeView.select(props) })
        })
        widthInput.input.addEventListener('change', function () { nodeView.run('Resize image', commitSize) })
        heightInput.input.addEventListener('change', function () { nodeView.run('Resize image', commitSize) })
        alignmentInput.addEventListener('change', function () {
          nodeView.run('Reposition image', function () {
            nodeView.updateAttributes(props, { align: alignmentInput.value })
          })
        })
        editCaption.addEventListener('click', function () {
          nodeView.run('Edit image caption', function () {
            var value = window.prompt('Image caption:', String(currentNode.attrs.caption || ''))
            if (value !== null) nodeView.updateAttributes(props, { caption: value })
          })
        })
        remove.addEventListener('click', function () {
          nodeView.run('Remove image', function () { nodeView.remove(props) })
        })
        render()

        return {
          dom: figure,
          update: function (node) {
            if (node.type.name !== 'documentImage') return false
            currentNode = node
            render()
            return true
          },
          selectNode: function () { figure.classList.add('is-selected') },
          deselectNode: function () { figure.classList.remove('is-selected') },
          stopEvent: function (event) { return toolbar.contains(event.target) }
        }
      }

      var ImageBlock = Node.create({
        name: 'documentImage',
        group: 'block',
        atom: true,
        draggable: true,
        selectable: true,
        addAttributes: function () {
          return {
            assetId: { default: null },
            widthMm: { default: 120 },
            heightMm: { default: 80 },
            align: { default: 'center' },
            alt: { default: '' },
            caption: { default: null },
            preserveAspectRatio: { default: true }
          }
        },
        parseHTML: function () { return [{ tag: 'figure[data-tndrft-image]' }] },
        renderHTML: function (context) {
          return ['figure', mergeAttributes(context.HTMLAttributes, { 'data-tndrft-image': 'true' }), ['span', {}, 'Image']]
        },
        addNodeView: function () { return createImageView }
      })

      function createDrawingView(props) {
        var currentNode = props.node
        var drawing = false
        var activeStroke = null
        var wrapper = document.createElement('div')
        wrapper.className = 'tndrft-node tndrft-drawing'
        var toolbar = document.createElement('div')
        toolbar.className = 'tndrft-node-toolbar'
        var colorLabel = document.createElement('label')
        colorLabel.textContent = 'Pen '
        var color = document.createElement('input')
        color.type = 'color'
        color.value = '#111111'
        color.title = 'Pen color'
        color.setAttribute('aria-label', 'Pen color')
        colorLabel.append(color)
        var thickness = numberInput('Stroke', 0.2, 8, 0.7)
        thickness.input.step = '0.1'
        var width = numberInput('W', 40, 190, Number(currentNode.attrs.widthMm || 150))
        var height = numberInput('H', 25, 260, Number(currentNode.attrs.heightMm || 85))
        var clear = document.createElement('button')
        clear.type = 'button'
        clear.textContent = 'Clear'
        clear.title = 'Clear drawing'
        var remove = document.createElement('button')
        remove.type = 'button'
        remove.textContent = 'Remove'
        remove.className = 'danger'
        remove.title = 'Remove drawing'
        var canvas = document.createElement('canvas')
        var caption = document.createElement('figcaption')
        var editCaption = document.createElement('button')
        editCaption.type = 'button'
        editCaption.textContent = 'Caption'
        editCaption.title = 'Edit canvas caption'
        toolbar.append(colorLabel, thickness.label, width.label, height.label, editCaption, clear, remove)
        wrapper.append(toolbar, canvas, caption)

        function strokes() {
          var value = currentNode.attrs.strokes
          if (!Array.isArray(value)) return []
          return value.map(function (candidate) {
            var stroke = candidate && typeof candidate === 'object' ? candidate : {}
            var points = Array.isArray(stroke.points) ? stroke.points.map(function (candidatePoint) {
              var point = candidatePoint && typeof candidatePoint === 'object' ? candidatePoint : {}
              return {
                x: Math.max(0, Math.min(1, nonNegativeNumber(point.x))),
                y: Math.max(0, Math.min(1, nonNegativeNumber(point.y)))
              }
            }) : []
            return {
              color: typeof stroke.color === 'string' ? stroke.color : '#111111',
              thicknessMm: positiveNumber(stroke.thicknessMm, 0.7),
              points: points
            }
          })
        }

        function drawStroke(context, stroke, widthPx, heightPx) {
          if (!stroke.points.length) return
          context.beginPath()
          context.strokeStyle = stroke.color || '#111111'
          context.lineWidth = Math.max(0.5, positiveNumber(stroke.thicknessMm, 0.7) * 3.7795275591)
          context.moveTo(stroke.points[0].x * widthPx, stroke.points[0].y * heightPx)
          stroke.points.slice(1).forEach(function (point) {
            context.lineTo(point.x * widthPx, point.y * heightPx)
          })
          context.stroke()
        }

        function resizeAndDraw() {
          var widthMm = positiveNumber(currentNode.attrs.widthMm, 150)
          var heightMm = positiveNumber(currentNode.attrs.heightMm, 85)
          var cssWidth = Math.max(150, Math.round(widthMm * 3.7795275591))
          var cssHeight = Math.max(95, Math.round(heightMm * 3.7795275591))
          var ratio = Math.max(1, Math.min(2, window.devicePixelRatio || 1))
          canvas.style.width = cssWidth + 'px'
          canvas.style.height = cssHeight + 'px'
          canvas.width = Math.round(cssWidth * ratio)
          canvas.height = Math.round(cssHeight * ratio)
          var context = canvas.getContext('2d')
          if (!context) return
          context.setTransform(ratio, 0, 0, ratio, 0, 0)
          context.fillStyle = String(currentNode.attrs.background || '#ffffff')
          context.fillRect(0, 0, cssWidth, cssHeight)
          context.lineCap = 'round'
          context.lineJoin = 'round'
          strokes().forEach(function (stroke) { drawStroke(context, stroke, cssWidth, cssHeight) })
          width.input.value = String(widthMm)
          height.input.value = String(heightMm)
          var captionText = String(currentNode.attrs.caption || '')
          caption.textContent = captionText
          caption.hidden = !captionText
        }

        function pointFromEvent(event) {
          var rect = canvas.getBoundingClientRect()
          return {
            x: Math.max(0, Math.min(1, (event.clientX - rect.left) / rect.width)),
            y: Math.max(0, Math.min(1, (event.clientY - rect.top) / rect.height))
          }
        }

        function finishStroke() {
          nodeView.run('Commit drawing stroke', function () {
            if (!drawing || !activeStroke) return
            drawing = false
            var next = strokes()
            next.push(activeStroke)
            activeStroke = null
            nodeView.updateAttributes(props, { strokes: next })
          })
        }

        wrapper.addEventListener('pointerdown', function (event) {
          if (toolbar.contains(event.target)) return
          nodeView.run('Select canvas', function () { nodeView.select(props) })
        })
        canvas.addEventListener('pointerdown', function (event) {
          nodeView.run('Start drawing stroke', function () {
            event.preventDefault()
            canvas.setPointerCapture(event.pointerId)
            drawing = true
            activeStroke = {
              color: color.value,
              thicknessMm: positiveNumber(thickness.input.value, 0.7),
              points: [pointFromEvent(event)]
            }
          })
        })
        canvas.addEventListener('pointermove', function (event) {
          nodeView.run('Draw stroke', function () {
            if (!drawing || !activeStroke) return
            activeStroke.points.push(pointFromEvent(event))
            var context = canvas.getContext('2d')
            if (context) {
              var rect = canvas.getBoundingClientRect()
              resizeAndDraw()
              drawStroke(context, activeStroke, rect.width, rect.height)
            }
          })
        })
        canvas.addEventListener('pointerup', finishStroke)
        canvas.addEventListener('pointercancel', finishStroke)
        function commitSize() {
          nodeView.updateAttributes(props, {
            widthMm: positiveNumber(width.input.value, 150),
            heightMm: positiveNumber(height.input.value, 85)
          })
        }
        width.input.addEventListener('change', function () { nodeView.run('Resize drawing', commitSize) })
        height.input.addEventListener('change', function () { nodeView.run('Resize drawing', commitSize) })
        editCaption.addEventListener('click', function () {
          nodeView.run('Edit canvas caption', function () {
            var value = window.prompt('Canvas caption:', String(currentNode.attrs.caption || ''))
            if (value !== null) nodeView.updateAttributes(props, { caption: value })
          })
        })
        clear.addEventListener('click', function () {
          nodeView.run('Clear drawing', function () { nodeView.updateAttributes(props, { strokes: [] }) })
        })
        remove.addEventListener('click', function () {
          nodeView.run('Remove drawing', function () { nodeView.remove(props) })
        })
        resizeAndDraw()

        return {
          dom: wrapper,
          update: function (node) {
            if (node.type.name !== 'drawingBlock') return false
            currentNode = node
            resizeAndDraw()
            return true
          },
          selectNode: function () { wrapper.classList.add('is-selected') },
          deselectNode: function () { wrapper.classList.remove('is-selected') },
          stopEvent: function (event) { return wrapper.contains(event.target) }
        }
      }

      var DrawingBlock = Node.create({
        name: 'drawingBlock',
        group: 'block',
        atom: true,
        selectable: true,
        draggable: true,
        addAttributes: function () {
          return {
            widthMm: { default: 150 },
            heightMm: { default: 85 },
            align: { default: 'center' },
            background: { default: '#ffffff' },
            strokes: { default: [] },
            caption: { default: null }
          }
        },
        parseHTML: function () { return [{ tag: 'div[data-tndrft-drawing]' }] },
        renderHTML: function (context) {
          return ['div', mergeAttributes(context.HTMLAttributes, { 'data-tndrft-drawing': 'true' })]
        },
        addNodeView: function () { return createDrawingView }
      })

      return [ImageBlock, DrawingBlock]
    }
  })
})()
