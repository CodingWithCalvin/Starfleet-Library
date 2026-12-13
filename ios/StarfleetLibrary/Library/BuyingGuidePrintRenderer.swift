import UIKit

class BuyingGuidePrintRenderer: UIPrintPageRenderer {
    static let title = "Starfleet Library · Buying Guide"
    private static let textOptions: NSStringDrawingOptions = [.usesLineFragmentOrigin, .usesFontLeading]
    private let sections: [(heading: NSAttributedString, entries: [NSAttributedString])]
    private let gap: CGFloat = 7
    private let padding: CGFloat = 6
    private let checkboxSpace: CGFloat = 13
    private let headerHeightInPoints: CGFloat = 34
    private var contentBounds = CGRect.null
    private var pages = [[Cell]]()

    private struct Cell {
        let text: NSAttributedString
        let scale: CGFloat
        let frame: CGRect
        var isHeading = false
    }

    init(items: [GuideItem]) {
        let paragraph = NSMutableParagraphStyle()
        paragraph.lineBreakMode = .byWordWrapping
        paragraph.paragraphSpacing = 2
        let title: [NSAttributedString.Key: Any] = [.font: UIFont.boldSystemFont(ofSize: 11), .foregroundColor: UIColor.black,
                                                    .paragraphStyle: paragraph]
        let details: [NSAttributedString.Key: Any] = [.font: UIFont.systemFont(ofSize: 9.5), .foregroundColor: UIColor.black,
                                                      .paragraphStyle: paragraph]
        var reasonHeading = details
        reasonHeading[.font] = UIFont.boldSystemFont(ofSize: 9.5)
        func card(_ item: GuideItem) -> NSAttributedString {
            let text = NSMutableAttributedString(string: item.title, attributes: title)
            text.append(NSAttributedString(string: "\n" + item.identityLines.joined(separator: "\n"), attributes: details))
            text.append(NSAttributedString(string: "\n" + GuideItem.explanationHeading, attributes: reasonHeading))
            for reason in item.explanationLines {
                text.append(NSAttributedString(string: "\n" + reason, attributes: details))
            }
            return text
        }
        sections = GuideSection.grouped(items).map { section in
            (NSAttributedString(string: section.heading, attributes: title), section.items.map(card))
        }
        super.init()
    }

    override var numberOfPages: Int {
        paginate()
        return max(1, pages.count)
    }

    private func paginate() {
        let bounds = printableRect.intersection(paperRect.insetBy(dx: 36, dy: 36))
        guard bounds != contentBounds else { return }
        contentBounds = bounds
        pages = []
        let width = (bounds.width - 2 * gap) / 3
        let textWidth = width - 2 * padding - checkboxSpace
        let top = bounds.minY + headerHeightInPoints
        let availableHeight = bounds.maxY - top
        guard !bounds.isNull, textWidth > 0, availableHeight >= 2 * padding + 32 else { return }
        var page: [Cell] = []
        var y = top
        for (heading, entries) in sections {
            let label = size(heading, width: bounds.width, maxHeight: availableHeight / 4)
            let headingHeight = label.height + 4
            for start in stride(from: 0, to: entries.count, by: 3) {
                let row = entries[start..<min(start + 3, entries.count)].map { text in
                    size(text, width: textWidth, maxHeight: availableHeight - headingHeight - 2 * padding)
                }
                let rowHeight = (row.map(\.height).max() ?? 0) + 2 * padding
                // A heading stays with its first row and repeats on each continuation page.
                if !page.isEmpty && y + (start == 0 ? headingHeight : 0) + rowHeight > bounds.maxY {
                    pages.append(page)
                    page = []
                    y = top
                }
                if start == 0 || page.isEmpty {
                    let frame = CGRect(x: bounds.minX, y: y, width: bounds.width, height: label.height)
                    page.append(Cell(text: heading, scale: label.scale, frame: frame, isHeading: true))
                    y += headingHeight
                }
                for (column, dimensions) in row.enumerated() {
                    let x = bounds.minX + CGFloat(column) * (width + gap)
                    page.append(Cell(text: entries[start + column], scale: dimensions.scale,
                                     frame: CGRect(x: x, y: y, width: width, height: rowHeight)))
                }
                y += rowHeight + gap
            }
        }
        pages.append(page)
    }

    private func size(_ text: NSAttributedString, width: CGFloat, maxHeight: CGFloat) -> (height: CGFloat, scale: CGFloat) {
        func height(at scale: CGFloat) -> CGFloat {
            let lineArea = CGSize(width: width / scale, height: .greatestFiniteMagnitude)
            let measured = text.boundingRect(with: lineArea, options: Self.textOptions, context: nil)
            return max(10, (ceil(measured.height) + 2) * scale)
        }
        let fullHeight = height(at: 1)
        guard fullHeight > maxHeight else { return (fullHeight, 1) }
        // An unusually long single entry must still fit intact. Reflow it at the largest fitting scale.
        var fitting = maxHeight / fullHeight
        var upper: CGFloat = 1
        for _ in 0..<10 {
            let middle = (fitting + upper) / 2
            if height(at: middle) <= maxHeight { fitting = middle } else { upper = middle }
        }
        return (height(at: fitting), fitting)
    }

    override func drawPage(at pageIndex: Int, in pageBounds: CGRect) {
        paginate()
        guard pages.indices.contains(pageIndex), let context = UIGraphicsGetCurrentContext() else { return }
        let number = "Page \(pageIndex + 1) of \(pages.count)" as NSString
        let small: [NSAttributedString.Key: Any] = [.font: UIFont.systemFont(ofSize: 9), .foregroundColor: UIColor.black]
        let numberWidth = number.size(withAttributes: small).width
        number.draw(at: CGPoint(x: contentBounds.maxX - numberWidth, y: contentBounds.minY + 3), withAttributes: small)
        let heading = CGRect(x: contentBounds.minX, y: contentBounds.minY, width: contentBounds.width - numberWidth - 8, height: headerHeightInPoints)
        (Self.title as NSString).draw(in: heading, withAttributes: [.font: UIFont.boldSystemFont(ofSize: 14), .foregroundColor: UIColor.black])
        if sections.isEmpty {
            ("No titles match this selection." as NSString).draw(at: CGPoint(x: contentBounds.minX, y: contentBounds.minY + headerHeightInPoints), withAttributes: small)
        }
        for cell in pages[pageIndex] {
            context.saveGState()
            context.translateBy(x: cell.frame.minX, y: cell.frame.minY)
            if cell.isHeading {
                context.scaleBy(x: cell.scale, y: cell.scale)
                let area = CGRect(x: 0, y: 0, width: cell.frame.width / cell.scale, height: cell.frame.height / cell.scale)
                cell.text.draw(with: area, options: Self.textOptions, context: nil)
                context.restoreGState()
                continue
            }
            let outline = CGRect(origin: .zero, size: cell.frame.size).insetBy(dx: 0.5, dy: 0.5)
            context.setStrokeColor(gray: 0.55, alpha: 1)
            context.setLineWidth(0.75)
            context.stroke(outline)
            context.translateBy(x: padding, y: padding)
            context.setStrokeColor(UIColor.black.cgColor)
            context.setLineWidth(0.85)
            context.stroke(CGRect(x: 0.5, y: 2, width: 8, height: 8))
            context.translateBy(x: checkboxSpace, y: 0)
            context.scaleBy(x: cell.scale, y: cell.scale)
            let textBounds = CGRect(x: 0, y: 0, width: (cell.frame.width - checkboxSpace - 2 * padding) / cell.scale,
                                    height: (cell.frame.height - 2 * padding) / cell.scale)
            cell.text.draw(with: textBounds, options: Self.textOptions, context: nil)
            context.restoreGState()
        }
    }
}
