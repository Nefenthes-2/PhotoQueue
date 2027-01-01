/-
  Что меняет дополнительная поправка к Boost.
  Здесь x = log p̂, z = log q. Проверяются порядковые свойства рангов
  в упорядоченной аддитивной группе, без аппроксимации логарифмов.
  Связь со специальным экспоненциальным Boost выведена отдельно на бумаге.
-/
import Init
open Lean.Grind
namespace RankChange
variable {T : Type} [IntModule T] [LE T] [LT T] [Std.IsLinearOrder T]
  [Std.LawfulOrderLT T] [OrderedAdd T] [Min T] [Max T] [Std.LawfulOrderMin T] [Std.LawfulOrderMax T]
set_option linter.unusedSectionVars false
set_option linter.unusedVariables false

theorem high (a b : T) : a ≤ max a b ∧ b ≤ max a b :=
  (Std.LawfulOrderSup.max_le_iff _ _ _).mp (Std.le_refl _)
theorem low (a b : T) : min a b ≤ a ∧ min a b ≤ b :=
  (Std.LawfulOrderInf.le_min_iff _ _ _).mp (Std.le_refl _)
theorem mx (a b : T) : max a b = a ∨ max a b = b := Std.max_eq_or
theorem mn (a b : T) : min a b = a ∨ min a b = b := Std.min_eq_or
grind_pattern high => max a b
grind_pattern low => min a b
grind_pattern mx => max a b
grind_pattern mn => min a b

/-- Числитель доли s. Общий положительный знаменатель равен 2r. -/
def part (z r x : T) : T := max 0 (min (r+r) (z+r-x))

theorem ends {z r x : T} (hr : 0 < r) :
    0 ≤ part z r x ∧ part z r x ≤ r+r ∧
    (part z r x = 0 ↔ z+r ≤ x) ∧ (part z r x = r+r ↔ x ≤ z-r) := by
   unfold part
   grind

theorem middle {z r x : T} (l : z-r ≤ x) (h : x ≤ z+r) :
    part z r x = z+r-x := by unfold part; grind

theorem same_units (z r x h : T) : part (z+h) r (x+h) = part z r x := by
   unfold part
   rw [show z+h+r-(x+h)=z+r-x by grind]

theorem overlap {z r x y : T} (hr : 0 ≤ r) (le : y ≤ x) :
    part z r y - part z r x = max 0 (min x (z+r) - max y (z-r)) := by
   by_cases e : x ≤ z-r
   · have k : part z r y = r+r := by unfold part; grind
     have l : part z r x = r+r := by unfold part; grind
     rw [k,l]; grind
   by_cases f : z+r ≤ y
   · have k : part z r y = 0 := by unfold part; grind
     have l : part z r x = 0 := by unfold part; grind
     rw [k,l]; grind
   by_cases g : x ≤ z+r
   · have l := middle (z:=z) (r:=r) (x:=x) (by grind) g
     rw [l]
     by_cases h : z-r ≤ y
     · rw [middle h (by grind)]; grind
     · have k : part z r y = r+r := by unfold part; grind
       rw [k]; grind
   · have l : part z r x = 0 := by unfold part; grind
     rw [l]
     by_cases h : z-r ≤ y
     · rw [middle h (by grind)]; grind
     · have k : part z r y = r+r := by unfold part; grind
       rw [k]; grind

theorem decreasing {z r x y : T} (hr : 0 ≤ r) (le : y ≤ x) :
    part z r x ≤ part z r y := by
   have h := overlap (z:=z) hr le
   grind

/-
  A выигрывал без поправки, B выигрывает с поправкой.
  a,b — времена поступления, u,v — прежние сдвиги, p,q — добавочные.
  На равенстве рангов сохраняется более ранний A.
-/
theorem flip (a b u v p q : T) :
   (a-u ≤ b-v ∧ b-v-q < a-u-p) ↔
      (v-u ≤ b-a ∧ b-a < (v-u)+(q-p)) := by grind

theorem moves_right {a b u v p q : T}
    (initial : a-u ≤ b-v) (updated : b-v-q ≤ a-u-p)
    (tie : a-u = b-v → a-u-p = b-v-q → False)
    (aligned : p < q → u < v) :
    p < q ∧ u < v ∧ a < b := by
   have e : p < q := by grind
   exact ⟨e,aligned e,by have := aligned e; grind⟩

theorem same_arrival {a u v p q : T} (hu : v < u) (hp : q ≤ p) :
    a-u < a-v ∧ a-u-p < a-v-q := by grind

theorem always_short {a b t D B u v : T}
    (active : t-a < D) (arrived : b ≤ t) (bonus : D ≤ B) (size : u ≤ v) :
    b-v-B < a-u := by grind

theorem changed_size {a b u v p q x y z r : T}
    (hr : 0 ≤ r) (initial : a-u ≤ b-v) (updated : b-v-q ≤ a-u-p)
    (tie : a-u = b-v → a-u-p = b-v-q → False)
    (bonus : part z r y ≤ part z r x → q ≤ p)
    (base : y < x → u < v) :
    y < x ∧ a < b ∧ 0 < min x (z+r) - max y (z-r) := by
   have strict : p < q := by grind
   have bigger : part z r x < part z r y := by grind
   have smaller : y < x := by
     rcases Std.le_total (a:=x) (b:=y) with h|h
     · have e := decreasing (z:=z) hr h
       grind
     · by_cases eq : y=x
       · rw [eq] at bigger
         grind
       · grind
   have g := base smaller
   have ot := overlap (z:=z) hr (show y ≤ x by grind)
   exact ⟨smaller,by grind,by grind⟩

theorem boundary_six {a b t u v : Int} (older : t-a < 6000)
    (arrived : b ≤ t) (size : u ≤ v) : b-v-8000 < a-u :=
  always_short older arrived (by decide) size

theorem sample :
   part (100:Int) 30 80 = 50 ∧ part (100:Int) 30 125 = 5 ∧
   (0:Int)-100 ≤ 35-110 ∧ (35:Int)-110-50 < 0-100-5 ∧
   ¬ ((60:Int)-110-50 < 0-100-5) := by decide

/-
  Правило с плавной добавкой на одном состоянии всегда имеет тот же
  минимум, что и некоторое правило с жёстким порогом. tie означает
  преимущество рассматриваемого задания при равных ключах.
-/
def Ahead (a b : T) (tie : Prop) : Prop := a < b ∨ (a=b ∧ tie)

theorem stronger {a b c d : T} {tie : Prop} (win : Ahead a b tie)
    (diff : c-d ≤ a-b) : Ahead c d tie := by unfold Ahead at *; grind

variable [DecidableLE T]

def hard (size h bonus : T) := if size ≤ h then bonus else 0

/-- Выбираем в качестве порога прогноз победителя x. -/
theorem threshold_here {x y a b p q B : T} {tie : Prop}
    (win : Ahead (a-p) (b-q) tie) (cap : p ≤ B) (nn : 0 ≤ q)
    (ordered : y ≤ x → p ≤ q) :
    Ahead (a-hard x x B) (b-hard y x B) tie := by
   apply stronger win
   unfold hard
   rw [ite_eq_left (Std.le_refl x)]
   split <;> grind

/-- При равенстве изначальный победитель A сохраняет преимущество. -/
theorem needs_cut {x y a b B h : T} (earlier : a ≤ b) (pos : 0 ≤ B)
    (lateWins : b-hard y h B < a-hard x h B) :
    y ≤ h ∧ h < x := by
   unfold hard at lateWins
   split at lateWins <;> split at lateWins <;> grind

theorem no_fixed {x y u v a b c d B h : T} (earlier : a ≤ b)
    (earlier' : c ≤ d) (pos : 0 ≤ B) (apart : x ≤ v) :
    ¬ (b-hard y h B < a-hard x h B ∧ d-hard v h B < c-hard u h B) := by
   intro both
   have e := needs_cut earlier pos both.1
   have e' := needs_cut earlier' pos both.2
   grind

/-
  Фиксируем остальные параметры и общую историю решений. Сравнение
  победителя с каждым соперником задаёт линейное неравенство по B.
  Время и коэффициенты можно привести к общим целым тикам.
-/
structure Comparison where
   margin : Int
   slope : Int
   priority : Bool

def holdsAt (c : Comparison) (B : Int) : Prop :=
   if c.priority then c.margin ≤ B*c.slope else c.margin < B*c.slope

theorem stable {x y z : Int} (a : x ≤ y) (b : y ≤ z) (c : Comparison)
    (left : holdsAt c x) (right : holdsAt c z) : holdsAt c y := by
   by_cases nn : 0 ≤ c.slope
   · have h := Int.mul_le_mul_of_nonneg_right a nn
     unfold holdsAt at *
     cases e : c.priority <;> simp [e] at * <;> omega
   · have h := Int.mul_le_mul_of_nonneg_right b (show 0 ≤ -c.slope by omega)
     rw [Int.mul_neg,Int.mul_neg] at h
     unfold holdsAt at *
     cases e : c.priority <;> simp [e] at * <;> omega

theorem stable_all {x y z : Int} (a : x ≤ y) (b : y ≤ z) (cs : List Comparison)
    (left : ∀ c ∈ cs, holdsAt c x) (right : ∀ c ∈ cs, holdsAt c z) :
    ∀ c ∈ cs, holdsAt c y :=
   fun c h => stable a b c (left c h) (right c h)

/-
  Две независимые пары, порядок задан двумя флагами. Для наглядности
  длительности первых двух фоновых заданий различны. До обеих выдач
  все работы соответствующей пары уже в очереди.
-/
def starts (x y : Int) : List (Int × Int) → List Int
 | [] => []
 | (r,p)::q =>
   let t := max r x
   t :: starts (min (t+p) (max t y)) (max (t+p) (max t y)) q

def trace (a b c d : Int) (one two : Bool) :=
   let p := if one then [(1100,b),(100,a)] else [(100,a),(1100,b)]
   let q := if two then [(3100,d),(2100,c)] else [(2100,c),(3100,d)]
   starts 0 0 ([(0,1100),(0,1500)] ++ p ++ [(2000,1100),(2000,1500)] ++ q)

theorem good_case :
    trace 160 128 220 176 true true = [0,0,1100,1228,2000,2000,3100,3276] ∧
    (trace 160 128 220 176 false false).sum -
    (trace 160 128 220 176 true true).sum = 76 := by decide

theorem no_joint (i j : Bool) (different : ¬ (i=true ∧ j=true)) :
    (trace 160 128 220 176 true true).sum + 32 ≤ (trace 160 128 220 176 i j).sum := by
   cases i <;> cases j <;> first | decide | simp at different

theorem harmful_case :
    (trace 100 200 110 220 true true).sum -
    (trace 100 200 110 220 false false).sum = 210 ∧
    (80:Int) ≤ 100 ∧ (100:Int) ≤ 320 ∧ (64:Int) ≤ 200 ∧ (200:Int) ≤ 256 ∧
    (110:Int) ≤ 110 ∧ (110:Int) ≤ 440 ∧ (88:Int) ≤ 220 ∧ (220:Int) ≤ 352 := by decide

theorem bands_disjoint : (160:Int) < 176 ∧ 5^4 > 2*(4:Nat)^4 := by decide

/-
  На четырнадцати снимках добавляется третья пара и два будущих
  поступления. Выбор в каждой паре происходит при возрасте 1000.
  Сравниваем с любым общим масштабом экспоненциального Boost,
  любыми общими неотрицательной добавкой, порогом и отсечкой.
-/

/-- E k соответствует exp(k/τ). F переводит знаменатель в разность
    базовых сдвигов по формуле τ log(1 + 1/den). -/
theorem margins (E : Nat → T) (F : T → T)
    (pos : ∀ k, 0 < E k) (inc : ∀ i j, i ≤ j → E i ≤ E j)
    (dec : ∀ u v, 0 < u → u ≤ v → F v ≤ F u) :
    F (E 32 + E 64 + E 96 + E 128) ≤ F (E 40 + E 80) ∧
    F (E 44 + E 88 + E 132 + E 176) ≤ F (E 40 + E 80) := by
   have e := pos 40
   have f := pos 80
   have hp : 0 < E 40 + E 80 := by grind
   constructor
   · apply dec _ _ hp
     have a := pos 32
     have b := pos 64
     have c := inc 40 96 (by decide)
     have d := inc 80 128 (by decide)
     grind
   · apply dec _ _ hp
     have a := inc 40 44 (by decide)
     have b := inc 80 88 (by decide)
     have c := pos 132
     have d := pos 176
     grind

def jump (x y h : Nat) (B : T) : T := if y ≤ h ∧ h < x then B else 0

/-- active означает, что при общем возрасте пары ещё не включился FIFO.
    Из-за целочисленных значений прогнозов достаточно порога h в Nat. -/
def vote [DecidableLT T] (active : Bool) (x y h : Nat) (age g B : T) : Bool :=
   decide (active = true ∧ age < g + jump x y h B)

theorem impossible_three [DecidableLT T] (active : Bool) (h : Nat)
    {age g₁ g₂ g₃ B : T} (nn : 0 ≤ B) (lo : g₁ ≤ g₃) (hi : g₂ ≤ g₃) :
    ¬ (vote active 160 128 h age g₁ B = true ∧
       vote active 220 176 h age g₂ B = true ∧
       vote active 120 80 h age g₃ B = false) := by
   intro ⟨a,b,c⟩
   unfold vote at a b c
   have ea := _root_.of_decide_eq_true a
   have eb := _root_.of_decide_eq_true b
   have ec := _root_.of_decide_eq_false c
   have z : 0 ≤ jump 120 80 h B := by unfold jump; split <;> grind
   have bound : g₃ ≤ age := by grind
   by_cases e : h < 160
   · have k : jump 220 176 h B = 0 := ite_eq_right (by omega)
     rw [k] at eb
     grind
   · have k : jump 160 128 h B = 0 := ite_eq_right (by omega)
     rw [k] at ea
     grind

def fullTrace (i j k : Bool) :=
   let p := if i then [(1100,128),(100,160)] else [(100,160),(1100,128)]
   let q := if j then [(3100,176),(2100,220)] else [(2100,220),(3100,176)]
   let r := if k then [(5100,80),(4100,120)] else [(4100,120),(5100,80)]
   starts 0 0 ([(0,1100),(0,1500)] ++ p ++ [(2000,1100),(2000,1500)] ++ q ++
         [(4000,1100),(4000,1180)] ++ r ++ [(5220,80),(5260,80)])

theorem full_cost (i j k : Bool) :
    (fullTrace i j k).sum =
      41464 + (if i then 0 else 32) + (if j then 0 else 44) + (if k then 40 else 0) := by
   cases i <;> cases j <;> cases k <;> decide

theorem loss_three (i j k : Bool) (h : ¬(i=true ∧ j=true ∧ k=false)) :
    (fullTrace true true false).sum + 32 ≤ (fullTrace i j k).sum := by
   rw [full_cost,full_cost]
   cases i <;> cases j <;> cases k <;> first | decide | simp at h

theorem all_scales [DecidableLT T] (active : Bool) (h : Nat)
    {age g₁ g₂ g₃ B : T} (nn : 0 ≤ B) (lo : g₁ ≤ g₃) (hi : g₂ ≤ g₃) :
    (fullTrace true true false).sum + 32 ≤
       (fullTrace (vote active 160 128 h age g₁ B)
                  (vote active 220 176 h age g₂ B)
                  (vote active 120 80 h age g₃ B)).sum :=
   loss_three _ _ _ (impossible_three active h nn lo hi)

theorem best_step :
    (fullTrace false true false).sum = (fullTrace true true false).sum + 32 ∧
    fullTrace true true false =
       [0,0,1100,1228,2000,2000,3100,3276,4000,4000,5100,5180,5220,5260] ∧
    (fullTrace true true true).sum = (fullTrace true true false).sum + 40 := by decide

end RankChange
