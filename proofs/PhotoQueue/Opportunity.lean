/-
Почему учёт второго процесса может ухудшить среднее.
Две ветви отличаются единственным решением внутри закрытой пары.
Теорема long_third_sharp даёт семейство примеров. В Example проверены
четыре полные трассы, включая поступления, закрытие группы и порог.
В этой модели нижняя и верхняя оценки равны фактической длительности.
Lean 4.36.0, только Init. Единица времени произвольна.
-/
import Init
open Lean.Grind
namespace Opportunity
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

local notation "V" => List T
local notation "Job" => T × T
local notation "Jobs" => List (T × T)

def copies (a : T) : Nat → T
  | 0 => 0
  | n+1 => a + copies a n

theorem copies_le {a b : T} (h : a ≤ b) (n : Nat) :
    copies a n ≤ copies b n := by
  induction n with
  | zero => exact Std.le_refl _
  | succ n ih => exact OrderedAdd.add_le_add h ih

set_option maxHeartbeats 650000

def duo (a b : T) : V → T
 | [] => 0
 | p::q => a + duo (min (a+p) b) (max (a+p) b) q

def serial (a : T) : V → T
 | [] => 0
 | p::q => a + serial (a+p) q

def total : V → T
 | [] => 0
 | p::q => p + total q

theorem serial_diff (a u : T) (q : V) : serial u q - serial a q = copies (u-a) q.length := by
  induction q generalizing a u with
  | nil => simp only [serial,copies,List.length_nil]; grind
  | cons p q ih =>
    have e := ih (a+p) (u+p)
    rw [show u+p-(a+p) = u-a by grind] at e
    simp only [serial,List.length_cons,copies]
    grind

theorem serial_eq {a b : T} {q : V} (pos : ∀ z ∈ q, (0:T) ≤ z)
    (enough : a + total q ≤ b) : duo a b q = serial a q := by
  induction q generalizing a b with
  | nil => rfl
  | cons p q ih =>
    have nn : ∀ z ∈ q, (0:T) ≤ z := fun z hz => pos z (by simp [hz])
    have mass : (0:T) ≤ total q := by
      clear ih enough pos
      induction q with
      | nil => exact Std.le_refl _
      | cons x q ih =>
        have hx := nn x (by simp)
        have hq := ih (fun z hz => nn z (by simp [hz]))
        rw [total]; grind
    rw [total] at enough
    rw [duo,serial,show min (a+p) b=a+p by grind, show max (a+p) b=b by grind]
    rw [ih nn (by grind)]

/-
  Семейство, где первое допустимое дополнительно решение NextUpper
  ухудшает сумму даже при идеальном прогнозе. Хвост начинается длинным c.
  В enough для простоты учитывается и длительность последнего задания.
-/
theorem long_third {a b t c u : T} (r : V) (ht : 0 ≤ t) (h1 : t ≤ b) (h2 : b ≤ a)
    (pos : ∀ i ∈ u::r, 0 ≤ i) (enough : t+a+total (u::r) ≤ b+c) :
    duo 0 t (b::a::c::u::r) - duo 0 t (a::b::c::u::r) =
       copies (min t (a-b)) r.length := by
   let s := min (t+b) a
   let l := max (t+b) a
   have nn : 0 ≤ total (u::r) := by
     clear enough
     generalize u::r = q at *
     induction q with
     | nil => exact Std.le_refl _
     | cons j q ih =>
       have hj := pos j (by simp)
       have hq := ih (fun i hi => pos _ (by simp [hi]))
       rw [total]
       grind
   have l1 : l ≤ t+a := by unfold l; grind
   have s1 : b ≤ s := by unfold s; grind
   have a1 : t+a ≤ b+c := by grind
   have a2 : l ≤ s+c := by grind
   have fSerial := serial_eq (a:=l) (b:=s+c) pos (by grind)
   have pSerial := serial_eq (a:=t+a) (b:=b+c) pos enough
   have diff := serial_diff l (t+a) (u::r)
   have e : t+a-l = min t (a-b) := by unfold l; grind
   have e' : s-b = min t (a-b) := by unfold s; grind
   rw [List.length_cons,e,copies] at diff
   have f3 : duo 0 t (a::b::c::u::r) = t + (s + serial l (u::r)) := by
     rw [duo,show (0:T)+a=a by grind, show min a t=t by grind, show max a t=a by grind,duo]
     change 0 + (t + duo s l (c::u::r)) = _
     rw [duo,show min (s+c) l=l by grind, show max (s+c) l=s+c by grind, fSerial]
     grind
   have p3 : duo 0 t (b::a::c::u::r) = t + (b + serial (t+a) (u::r)) := by
     rw [duo,show (0:T)+b=b by grind, show min b t=t by grind, show max b t=b by grind,duo,
       show min (t+a) b=b by grind,show max (t+a) b=t+a by grind,duo,
       show min (b+c) (t+a)=t+a by grind,show max (b+c) (t+a)=b+c by grind,pSerial]
     grind
   rw [p3,f3]
   grind

/- Исключаем последнюю длительность из достаточного условия. -/
theorem replace_last (a b : T) (q : V) (x y : T) :
   duo a b (q++[x]) = duo a b (q++[y]) := by
   induction q generalizing a b with
   | nil => simp only [List.nil_append,duo]
   | cons p q ih => rw [List.cons_append,List.cons_append,duo,duo,ih]

theorem total_append_zero (q : V) : total (q++[0]) = total q := by
   induction q with
   | nil => simp only [List.nil_append,total]; grind
   | cons p q ih => rw [List.cons_append,total,total,ih]

theorem long_third_sharp {a b t c u z : T} (r : V) (ht : 0 ≤ t) (h1 : t ≤ b) (h2 : b ≤ a)
    (pos : ∀ i ∈ u::r, 0 ≤ i) (enough : t+a+total (u::r) ≤ b+c) :
    duo 0 t (b::a::c::u::(r++[z])) - duo 0 t (a::b::c::u::(r++[z])) =
       copies (min t (a-b)) (r.length+1) := by
   have nn : ∀ i ∈ (u::r)++[0], 0 ≤ i := by
     intro i hi
     rcases List.mem_append.mp hi with hl|hr
     · exact pos _ hl
     · simp at hr
       subst i
       exact Std.le_refl _
   have ok : t+a+total ((u::r)++[0]) ≤ b+c := by rw [total_append_zero]; exact enough
   rw [List.cons_append] at nn ok
   have h := long_third (u:=u) (r++[0]) ht h1 h2 nn ok
   rw [List.length_append,List.length_singleton] at h
   change duo 0 t ((b::a::c::u::r)++[z]) - duo 0 t ((a::b::c::u::r)++[z]) = _
   rw [replace_last _ _ _ z 0,replace_last _ _ _ z 0]
   exact h

theorem opportunity_both_signs :
    (5900:Int) + min 200 100 ≤ 6000 ∧ (5900:Int) + 200 > 6000 ∧
    duo (0:Int) 100 [300,200,400,100,100] = 1100 ∧
    duo (0:Int) 100 [200,300,400,100,100] = 1200 ∧
    duo (0:Int) 100 [300,200,100,400,100] = 1100 ∧
    duo (0:Int) 100 [200,300,100,400,100] = 1000 := by decide

/-
  Конкретный короткий поток. Два исполнителя. Все времена в миллисекундах.
  Прогноз равен длительности. Порядок приёма зафиксирован идентификатором.
  Параметр extra выбирает правило с учётом второго исполнителя.
  Функция проверяет, что каждый шаг указанной трассы соответствует правилу.
-/
namespace Example
structure Photo where
  id : Nat
  arrival : Nat
  size : Nat
  deriving DecidableEq, Repr

def photos (c d : Nat) : List Photo :=
  [⟨1,0,1000⟩,⟨2,0,1000⟩,⟨3,0,1000⟩,⟨4,0,1000⟩,⟨5,0,1000⟩,⟨6,0,1000⟩,
   ⟨7,0,1400⟩,⟨8,0,1500⟩,⟨9,0,1500⟩,⟨10,0,1500⟩,⟨11,0,1500⟩,
   ⟨12,0,1500⟩,⟨13,0,1500⟩,⟨14,0,1500⟩,
   ⟨15,3000,300⟩,⟨16,3001,200⟩,⟨17,3060,c⟩,⟨18,3061,d⟩,⟨19,3062,100⟩]

def peak (recent : List Nat) : Nat :=
  match recent with
  | [] => 0
  | _::xs => if recent.length < 10 then 0
             else max ((recent.take 10).sum / 10) (peak xs)

def best (j : Photo) : List Photo → Photo
  | [] => j
  | x::xs => best (if x.size < j.size then x else j) xs

def choose (extra : Bool) (x y g : Nat) (past : List Nat) (j : Photo) (q : List Photo) :
    Photo × Nat :=
  let now := max x j.arrival
  let age := now - j.arrival
  let theta := max 3000 (min 6000 (peak (past.take 1000) - 3000))
  let count := if g > 0 then g else if age < theta then 0
               else 1 + (q.takeWhile (fun p => decide (p.arrival ≤ min (now-theta) (j.arrival+50)))).length
  let subset := if count = 0 then q.takeWhile (fun p => decide (p.arrival ≤ now))
                else q.take (count-1)
  let trial := best j subset
  let bound := if extra then min trial.size (y-now) else trial.size
  (if age ≥ 6000 ∨ age + bound > 6000 then j else trial, count-1)

abbrev Trace := List (Nat × Nat)
def check (extra : Bool) (x y g : Nat) (past : List Nat) :
    List Photo → Trace → Bool
  | [], [] => true
  | j::q, (id,t)::r =>
    let pick := choose extra x y g past j q
    (id == pick.1.id) && (t == max x j.arrival) &&
        check extra (min (t+pick.1.size) (max t y)) (max (t+pick.1.size) (max t y))
          pick.2 ((t-pick.1.arrival)::past) ((j::q).erase pick.1) r
  | _, _ => false
termination_by structural _ trace => trace

def old : Trace :=
   [(1,0),(2,0),(3,1000),(4,1000),(5,2000),(6,2000),(7,3000),(8,3000),
    (9,4400),(10,4500),(11,5900),(12,6000),(13,7400),(14,7500)]

def jobUpper : Trace := old ++ [(15,8900),(16,9000),(17,9200),(18,9200),(19,9300)]
def nextBad : Trace := old ++ [(16,8900),(15,9000),(17,9100),(18,9300),(19,9400)]
def nextGood : Trace := old ++ [(16,8900),(15,9000),(17,9100),(18,9200),(19,9300)]

def flow (js : List Photo) (ts : Trace) : Nat :=
   (ts.map Prod.snd).sum + (js.map Photo.size).sum - (js.map Photo.arrival).sum

set_option maxRecDepth 8192
set_option maxHeartbeats 3000000

theorem totals :
    flow (photos 400 100) jobUpper = 97116 ∧ flow (photos 400 100) nextBad = 97216 ∧
    flow (photos 100 400) jobUpper = 97116 ∧ flow (photos 100 400) nextGood = 97016 := by decide

theorem history :
    peak [7500,7400,6000,5900,4500,4400,3000,3000,2000,2000,1000,1000,0,0] = 4570 := by decide

theorem pathOne : check false 0 0 0 [] (photos 400 100) jobUpper = true := by decide
theorem pathTwo : check true 0 0 0 [] (photos 400 100) nextBad = true := by decide
theorem pathThree : check false 0 0 0 [] (photos 100 400) jobUpper = true := by decide
theorem pathFour : check true 0 0 0 [] (photos 100 400) nextGood = true := by decide

end Example

end Opportunity
