;; ============================================================================
;; v4.19 单会话出图：识别 → 选纸 → 页面设置(entmod) → -EXPORT 全部在一个
;; accoreconsole 进程内完成，省掉「识别一次冷启 + 出图一次冷启」中的一次。
;; 实测：单张 5.68s → 3.23s（−43%）；批量 8 路并行 15 张 15.1s → 8.2s（−46%）。
;;
;; C# 侧对应实现（改动本文件时必须同步核对）：
;;   PageSpec.Resolve            —— PageSpec.cs（选纸+比例+旋转，含 3% 容差与 4A0 兜底）
;;   BuildPageSetupScript        —— PlotSession.cs（组码字段与 Set() 语义）
;;   FrameExtractor.ParseResult  —— .out 跳过规则（BLOCKHINT/EXTENT/WARN/CANDIDATE/IMG/IMGR/G76/-1）
;;
;; 三条实测坑（勿改）：
;;   1) .out 首行是 EXTENT|全图范围，真图框在后面的 "x0 y0 x1 y1|层|来源" 行；
;;   2) extframe 内部 (command "._ZOOM" "_E") 会改 VIEWCTR/VIEWSIZE/EXTMIN/EXTMAX/CMDECHO，
;;      不复原则出图内容流全变；VIEWCTR/VIEWSIZE 只读，只能用 ZOOM _C 复原；
;;   3) 组码写入语义必须与 C# Set() 一致：组码不存在时不写入，仅 76 例外（有则替换、无则追加）。
;; ============================================================================

;; ---- 按分隔符切分成表 ----
(defun pd-split (s ch / lst i c item)
  (setq lst '() item "" i 1)
  (while (<= i (strlen s))
    (setq c (substr s i 1))
    (if (= c ch)
      (progn (setq lst (cons item lst)) (setq item ""))
      (setq item (strcat item c)))
    (setq i (1+ i)))
  (setq lst (cons item lst))
  (reverse lst))

;; ---- 按空白切分（过滤空串） ----
(defun pd-tokens (s / lst i c item)
  (setq lst '() item "" i 1)
  (while (<= i (strlen s))
    (setq c (substr s i 1))
    (if (or (= c " ") (= c "\t"))
      (progn (if (/= item "") (setq lst (cons item lst))) (setq item ""))
      (setq item (strcat item c)))
    (setq i (1+ i)))
  (if (/= item "") (setq lst (cons item lst)))
  (reverse lst))

;; ---- 辅助行判定：与 ParseResult 的 skip 前缀一一对应 ----
(defun pd-skip (line)
  (or (= (substr line 1 10) "BLOCKHINT|")
      (= (substr line 1 7)  "EXTENT|")
      (= (substr line 1 5)  "WARN|")
      (= (substr line 1 10) "CANDIDATE|")
      (= (substr line 1 4)  "IMG|")
      (= (substr line 1 5)  "IMGR|")
      (= (substr line 1 4)  "G76|")
      (= (substr line 1 3)  "-1|")))

;; ---- 组码有则替换、无则追加（仅 76 用） ----
(defun pd-set (code val le)
  (if (assoc code le)
    (subst (cons code val) (assoc code le) le)
    (append le (list (cons code val)))))

;; ---- 与 C# Set() 完全一致：组码不存在时不写入 ----
(defun pd-set0 (code val le)
  (if (assoc code le) (subst (cons code val) (assoc code le) le) le))

;; ---- 读 .out 求图框：返回 (minx miny maxx maxy) 或 nil ----
;;  注意：文件不存在时**不要** (exit) —— 公司版 lsp 若没写出 .out，我们要能返回 nil
;;  继续走通用版回退（这里退出整个会话就等于放弃了回退机会）。
(defun pd-box (outfile / f line parts box nums)
  (setq box nil)
  (setq f (open outfile "r"))
  (if (null f) (progn (princ "\nPDFDIRECT:NOFILE") box)
    (progn
      (while (setq line (read-line f))
        (setq line (vl-string-trim " \t\r\n" line))
        (if (and (null box) (/= line "") (not (pd-skip line)))
          (progn
            (setq parts (pd-split line "|"))
            (if (= (length parts) 3)
              (progn
                (setq nums (pd-tokens (nth 0 parts)))
                (if (= (length nums) 4) (setq box nums)))))))
      (close f)
      box)))

;; ---- 识别（含 ZOOM 状态复原）：company=1 先公司版、失败回退通用版 ----
(defun pd-identify (outfile company blockflag extrablocks / ctr size cmd box)
  (setq ctr (getvar "VIEWCTR") size (getvar "VIEWSIZE") cmd (getvar "CMDECHO"))
  (if (= company 1)
    (progn
      (vl-catch-all-apply 'extframe-company (list outfile))
      (command "_.ZOOM" "_C" ctr size)
      (setvar "CMDECHO" cmd)
      (setq box (pd-box outfile))
      (if (null box)
        (progn
          (princ "\nPDFDIRECT:COMPANY-MISS")
          (setq ctr (getvar "VIEWCTR") size (getvar "VIEWSIZE") cmd (getvar "CMDECHO"))
          (vl-catch-all-apply 'extframe (list outfile blockflag extrablocks))
          (command "_.ZOOM" "_C" ctr size)
          (setvar "CMDECHO" cmd)
          (setq box (pd-box outfile)))))
    (progn
      (vl-catch-all-apply 'extframe (list outfile blockflag extrablocks))
      (command "_.ZOOM" "_C" ctr size)
      (setvar "CMDECHO" cmd)
      (setq box (pd-box outfile))))
  box)

;; ---- 选纸 + 页面设置 + 导出（box 已给定） ----
(defun pd-plot (box margin plotter ctb lineweight /
                minx miny maxx maxy fw fh landscape
                longs shorts idx i tolL tolS longNeed shortNeed
                paperLong paperShort media paperW paperH
                winLong winShort s llx lly urx ury orgX orgY
                d lay le flags)
  (setq minx (atof (nth 0 box)) miny (atof (nth 1 box))
        maxx (atof (nth 2 box)) maxy (atof (nth 3 box)))
  (if (or (<= maxx minx) (<= maxy miny))
    (progn (princ "\nPDFDIRECT:BADBOX") (exit)))

  (setq fw (- maxx minx) fh (- maxy miny))
  (setq landscape (>= fw fh))

  ;; 选纸：逐行等价 PageSpec.Resolve（3% 容差，超出 4A0 兜底）
  (setq longs '(297.0 420.0 594.0 841.0 1189.0 1682.0 2378.0))
  (setq shorts (mapcar '(lambda (v) (fix (+ (/ v (sqrt 2.0)) 0.5))) longs))
  (setq longNeed (+ (if landscape fw fh) (* 2.0 margin)))
  (setq shortNeed (+ (if landscape fh fw) (* 2.0 margin)))
  (setq idx -1 i 0)
  (while (< i (length longs))
    (if (< idx 0)
      (progn
        (setq tolL (* (nth i longs) 1.03) tolS (* (nth i shorts) 1.03))
        (if (and (>= tolL longNeed) (>= tolS shortNeed)) (setq idx i))))
    (setq i (1+ i)))
  (if (< idx 0) (setq idx (1- (length longs))))

  (setq paperLong (nth idx longs) paperShort (nth idx shorts))
  (cond ((= idx 0) (setq media "ISO_full_bleed_A4_(210.00_x_297.00_MM)"    paperW 210.0  paperH 297.0))
        ((= idx 1) (setq media "ISO_full_bleed_A3_(297.00_x_420.00_MM)"    paperW 297.0  paperH 420.0))
        ((= idx 2) (setq media "ISO_full_bleed_A2_(420.00_x_594.00_MM)"    paperW 420.0  paperH 594.0))
        ((= idx 3) (setq media "ISO_full_bleed_A1_(594.00_x_841.00_MM)"    paperW 594.0  paperH 841.0))
        ((= idx 4) (setq media "ISO_full_bleed_A0_(841.00_x_1189.00_MM)"   paperW 841.0  paperH 1189.0))
        ((= idx 5) (setq media "ISO_full_bleed_2A0_(1189.00_x_1682.00_MM)" paperW 1189.0 paperH 1682.0))
        (t         (setq media "ISO_full_bleed_4A0_(1682.00_x_2378.00_MM)" paperW 1682.0 paperH 2378.0)))

  ;; 窗口 = 图框 ± margin；比例以窗口为分母（保证 frame+2M 完整落在纸上）
  (setq llx (- minx margin) lly (- miny margin)
        urx (+ maxx margin) ury (+ maxy margin))
  (setq winLong  (+ (if landscape fw fh) (* 2.0 margin))
        winShort (+ (if landscape fh fw) (* 2.0 margin)))
  (setq s (min (/ (- paperLong (* 2.0 margin)) winLong)
               (/ (- paperShort (* 2.0 margin)) winShort)))
  (if (<= s 0.0)
    (setq s (min (/ paperLong (if landscape fw fh)) (/ paperShort (if landscape fh fw)))))

  (setq orgX (/ (- paperW (* winShort s)) 2.0)
        orgY (/ (- paperH (* winLong s)) 2.0))

  ;; UCS 复位（仅当图纸保存过非世界 UCS；与 PlotSession.BuildScript 同一判据）
  (if (= (getvar "WORLDUCS") 0) (command "_.UCS" "_World"))

  ;; 页面设置 entmod（字段与 BuildPageSetupScript 一一对应）
  (setq d (dictsearch (namedobjdict) "ACAD_LAYOUT"))
  (setq lay (cdr (assoc 350 (member (cons 3 "Model") d))))
  (setq le (entget lay))
  (setq le (pd-set0 2 plotter le))
  (setq le (pd-set0 4 media le))
  (if (/= ctb "") (setq le (pd-set0 7 ctb le)))
  (setq le (pd-set 76 0 le))
  (setq le (pd-set0 40 0.0 le))
  (setq le (pd-set0 41 0.0 le))
  (setq le (pd-set0 42 0.0 le))
  (setq le (pd-set0 43 0.0 le))
  (setq le (pd-set0 44 paperW le))
  (setq le (pd-set0 45 paperH le))
  (setq le (pd-set0 46 orgX le))
  (setq le (pd-set0 47 orgY le))
  (setq le (pd-set0 48 llx le))
  (setq le (pd-set0 49 lly le))
  (setq le (pd-set0 140 urx le))
  (setq le (pd-set0 141 ury le))
  (setq flags (+ 4 (if (= lineweight 1) 128 0)))
  (setq le (pd-set0 70 (logior (logand (cdr (assoc 70 le)) -17) flags) le))
  (setq le (pd-set0 72 (if landscape 1 0) le))
  (setq le (pd-set0 73 1 le))
  (setq le (pd-set0 74 4 le))
  (setq le (pd-set0 142 s le))
  (setq le (pd-set0 143 1.0 le))
  (setq le (pd-set0 148 (- llx) le))
  (setq le (pd-set0 149 (- lly) le))
  (entmod le)

  ;; 导出（应答序列与 BuildScript 一致：W + 两角点 + 空行 + 空行）
  (command "_.-EXPORT" "PDF" "W"
           (strcat (rtos llx 2 6) "," (rtos lly 2 6))
           (strcat (rtos urx 2 6) "," (rtos ury 2 6))
           "" "")
  (princ (strcat "\nPDFDIRECT:OK|" media "|" (rtos s 2 8)
                 "|rot=" (if landscape "1" "0")
                 "|box=" (rtos minx 2 3) "," (rtos miny 2 3) "," (rtos maxx 2 3) "," (rtos maxy 2 3)))
  (princ))

;; ---- 入口：company=1 公司版（失败自动回退通用版）；=0 通用版 ----
(defun pd-run (outfile margin plotter ctb blockflag extrablocks lineweight company /
               box)
  (setvar "FILEDIA" 0)
  (setvar "BACKGROUNDPLOT" 0)
  (setq box (pd-identify outfile company blockflag extrablocks))
  (if (null box) (progn (princ "\nPDFDIRECT:NOBOX") (exit)))
  (pd-plot box margin plotter ctb lineweight))

;; 统一入口（C# 只调这一个）
(defun pd-try (outfile margin plotter ctb blockflag extrablocks lineweight company)
  (vl-catch-all-apply 'pd-run (list outfile margin plotter ctb blockflag extrablocks lineweight company)))
