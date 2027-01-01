/-
  Общие неизвестные длительности двух планов. Два одинаковых процесса,
  готовые снимки. В момент 0 один процесс свободен, другой доступен в r.
  Четвёртый запуск, обмен четырёх позиций и оценка по общим переменным.
  Любая линейно упорядоченная аддитивная шкала.
-/
import Init
open Lean.Grind
namespace SharedTimes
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

def sum (x y : T) : List T → T
 | [] => 0
 | p::q => x + sum (min (x+p) y) (max (x+p) y) q

theorem minmax (x y : T) : min x y + max x y = x+y := by grind

theorem two_left (x y p u : T) :
   sum x y [p,u] ≤ x+y ∧ (y ≤ x+p → sum x y [p,u] = x+y) := by
   simp only [sum]
   grind

/-- У второго шага известна сумма двух освобождений после него.
   Два следующих старта не могут суммарно оказаться позднее. -/
theorem four_upper (r a b c d : T) :
   sum 0 r [a,b,c,d] ≤ min a r + r + a + b := by
   let x := min a r + b
   let y := max a r
   have p := (two_left (min x y) (max x y) c d).1
   have e := minmax x y
   have t := minmax a r
   rw [sum,show (0:T)+a=a by grind,sum]
   change 0 + (min a r + sum (min x y) (max x y) [c,d]) ≤ _
   unfold x y at e
   grind

theorem four_exact (r a b c d : T) (small : a ≤ r) (turn : r ≤ a+b) :
   sum 0 r [a,b,c,d] = a+r+min (a+b) (r+c) := by
   have m : min a r = a := by grind
   have n : max a r = r := by grind
   have j : min (a+b) r = r := by grind
   have k : max (a+b) r = a+b := by grind
   rw [sum, show (0:T)+a=a by grind,m,n,sum,j,k,sum,sum,sum]
   have p : min (r+c) (a+b) = min (a+b) (r+c) := by grind
   rw [p]; grind

/-- В новом плане два последних снимка могут идти в любом порядке. -/
theorem four_lower {r a b c d : T} (small : a ≤ r) (turn : r ≤ a+b)
    (u v : T) :
   min (a+b) (r+c) - (d+d) ≤ sum 0 r [a,b,c,d] - sum 0 r [d,a,u,v] := by
   rw [four_exact r a b c d small turn]
   have h := four_upper r d a u v
   grind

theorem shared_bound {r a b c d rL rU aL aU bL cL dU : T}
    (rl : rL ≤ r) (ru : r ≤ rU) (al : aL ≤ a) (au : a ≤ aU)
    (bl : bL ≤ b) (cl : cL ≤ c) (du : d ≤ dU)
    (small : aU ≤ rL) (turn : rU ≤ aL+bL) (u v : T) :
    min (aL+bL) (rL+cL) - (dU+dU) ≤ sum 0 r [a,b,c,d] - sum 0 r [d,a,u,v] := by
   have h := four_lower (d:=d) (c:=c) (r:=r) (a:=a) (b:=b) (by grind) (by grind) u v
   grind

theorem twenty {r a b c d : Int}
    (rl : 200 ≤ r) (ru : r ≤ 220) (al : 100 ≤ a) (au : a ≤ 120)
    (bl : 160 ≤ b) (cl : 100 ≤ c) (du : d ≤ 120) :
    20 ≤ sum 0 r [a,b,c,d] - sum 0 r [d,a,c,b] :=
   shared_bound rl ru al au bl cl du (by decide) (by decide) c b

theorem example_exact :
    sum (0:Int) 200 [100,160,100,120] = 560 ∧
    sum (0:Int) 200 [120,100,100,160] = 540 ∧
    sum (0:Int) 220 [120,120,140,220] = 580 ∧
    (100:Int) < 120 := by decide

end SharedTimes
