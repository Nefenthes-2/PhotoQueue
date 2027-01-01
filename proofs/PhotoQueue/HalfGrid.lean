/-
  Два одинаковых процесса. Точное сведение общего готового продолжения
  к сетке с половинным шагом. Целые единицы базовой шкалы для исходных
  разрывов и концов интервалов. Любая двоичная дробь допустима в середине.
  Переход к архимедовой шкале доказан в Continuum.worst_grid.
-/
import Init

namespace HalfGrid

/-- g = c+d, h = c-d. Один вклад в сумму разностей равен d. -/
structure Pair where
   c : Int
   d : Int

def gap (x p : Int) := max (x-p) (p-x)

def advance (x : Pair) (p : Int) : Pair :=
   let z := x.c-p
   ⟨max (max z (-z)) (max x.d (-x.d)),
    max (min z x.d) (min (-z) (-x.d))⟩

theorem coordinates (x : Pair) (p : Int) :
   (advance x p).c + (advance x p).d = gap (x.c+x.d) p ∧
   (advance x p).c - (advance x p).d = gap (x.c-x.d) p := by
   simp only [advance,gap]
   omega

def value (x : Pair) : List Int → Int
 | [] => 0
 | p::q => x.d + value (advance x p) q

def drift (g h : Int) : List Int → Int
 | [] => 0
 | p::q => g-h + drift (gap g p) (gap h p) q

theorem value_drift (x : Pair) (q : List Int) :
   2 * value x q = drift (x.c+x.d) (x.c-x.d) q := by
   induction q generalizing x with
   | nil => rfl
   | cons p q ih =>
     have h := ih (advance x p)
     rw [(coordinates x p).1,(coordinates x p).2] at h
     rw [value,drift]
     omega

structure Round where
   f : Int → Int
   mono : ∀ a b, a ≤ b → f a ≤ f b
   odd : ∀ a, f (-a) = -f a
   shift : ∀ a i, f (a-4*i) = f a - 2*i
   even : ∀ i, f (i+i) = i

def left : Round where
   f := fun t => t/4 + (t+3)/4
   mono := by intros; omega
   odd := by intros; omega
   shift := by intros; omega
   even := by intros; omega

def right : Round where
   f := fun t => (t+1)/4 + (t+2)/4
   mono := by intros; omega
   odd := by intros; omega
   shift := by intros; omega
   even := by intros; omega

theorem split_tick (i : Int) : left.f i + right.f i = i := by
   simp only [left,right]
   omega

theorem low (r : Round) (a b : Int) :
    r.f (min a b) = min (r.f a) (r.f b) := by
   by_cases e : a ≤ b
   · rw [Int.min_eq_left e,Int.min_eq_left (r.mono _ _ e)]
   · have h : b ≤ a := by omega
     rw [Int.min_eq_right h,Int.min_eq_right (r.mono _ _ h)]

theorem high (r : Round) (a b : Int) :
    r.f (max a b) = max (r.f a) (r.f b) := by
   by_cases e : a ≤ b
   · rw [Int.max_eq_right e,Int.max_eq_right (r.mono _ _ e)]
   · have h : b ≤ a := by omega
     rw [Int.max_eq_left h,Int.max_eq_left (r.mono _ _ h)]

def reduced (r : Round) (x : Pair) : Pair := ⟨r.f x.c,r.f x.d⟩
def duration (r : Round) (x : Pair) (p : Int) := r.f x.c - r.f (x.c-p)

theorem commutes (r : Round) (x : Pair) (p : Int) :
   reduced r (advance x p) = advance (reduced r x) (duration r x p) := by
   have e : r.f x.c - (r.f x.c - r.f (x.c-p)) = r.f (x.c-p) := by omega
   simp only [reduced,advance,duration,high,low,r.odd,e]

theorem endpoints (r : Round) (x : Pair) {p a b : Int} (lo : 4*a ≤ p) (hi : p ≤ 4*b) :
   2*a ≤ duration r x p ∧ duration r x p ≤ 2*b := by
   have l := r.mono (x.c-p) (x.c-4*a) (by omega)
   have u := r.mono (x.c-4*b) (x.c-p) (by omega)
   rw [r.shift] at l u
   unfold duration
   omega

def reduceList (r : Round) (x : Pair) : List Int → List Int
 | [] => []
 | p::q => duration r x p :: reduceList r (advance x p) q

theorem split_value (x : Pair) (q : List Int) :
    value x q =
    value (reduced left x) (reduceList left x q) +
    value (reduced right x) (reduceList right x q) := by
   induction q generalizing x with
   | nil => rfl
   | cons p q ih =>
     simp only [reduceList,value,← commutes]
     have h : x.d = (reduced left x).d + (reduced right x).d := (split_tick x.d).symm
     have k := ih (advance x p)
     omega

/-- Квант равен 1/(2s). На каждой позиции может быть свой интервал. -/
inductive Fits (s : Int) : List (Int × Int) → List Int → Prop
 | nil : Fits s [] []
 | cons {a b p : Int} {is : List (Int × Int)} {q : List Int}
     (lo : 2*(s*a) ≤ p) (hi : p ≤ 2*(s*b)) (tail : Fits s is q) :
     Fits s ((a,b)::is) (p::q)

theorem shrink {s : Int} {is : List (Int × Int)} {q : List Int} (r : Round)
    (x : Pair) (ok : Fits (s+s) is q) : Fits s is (reduceList r x q) := by
   induction ok generalizing x with
   | nil => exact .nil
   | @cons a b p is q lo hi tail ih =>
     rw [Int.add_mul] at lo hi
     have e := endpoints r x (p:=p) (a:=s*a) (b:=s*b) (by omega) (by omega)
     exact .cons e.1 e.2 (ih (advance x p))

def scale : Nat → Int
 | 0 => 1
 | n+1 => scale n + scale n

def initial (s g h : Int) : Pair := ⟨s*(g+h),s*(g-h)⟩

theorem halve (r : Round) (s g h : Int) :
    reduced r (initial (s+s) g h) = initial s g h := by
   simp only [initial,reduced,Int.add_mul,r.even]

theorem dyadic (n : Nat) (g h : Int) {is : List (Int × Int)} {q : List Int}
    (ok : Fits (scale n) is q) :
    ∃ w, Fits 1 is w ∧
       value (initial (scale n) g h) q ≤ scale n * value (initial 1 g h) w := by
   induction n generalizing q with
   | zero => exact ⟨q,ok,by rw [scale,Int.one_mul]; omega⟩
   | succ n ih =>
     rw [scale] at ok ⊢
     let s := scale n
     let x := initial (s+s) g h
     have v := split_value x q
     have l := halve left s g h
     have r := halve right s g h
     change reduced left x = _ at l
     change reduced right x = _ at r
     rw [l,r] at v
     by_cases better : value (initial s g h) (reduceList left x q) ≤
                       value (initial s g h) (reduceList right x q)
     · obtain ⟨w,inBox,win⟩ := ih (shrink right x ok)
       refine ⟨w,inBox,?_⟩
       rw [Int.add_mul]
       change value x q ≤ _
       dsimp only [s] at v better
       omega
     · obtain ⟨w,inBox,win⟩ := ih (shrink left x ok)
       refine ⟨w,inBox,?_⟩
       rw [Int.add_mul]
       change value x q ≤ _
       dsimp only [s] at v better
       omega

/-
  Произвольная шкала с целой решёткой и архимедовым свойством.
  Величина tick 1 соответствует половине исходной единицы.
-/
theorem scale_pos (n : Nat) : 0 < scale n := by
   induction n with
   | zero => decide
   | succ n ih => rw [scale]; omega

theorem upper_fine (n : Nat) (g h M : Int) {is : List (Int × Int)}
    (base : ∀ w, Fits 1 is w → value (initial 1 g h) w ≤ M)
    {q : List Int} (ok : Fits (scale n) is q) :
    drift (scale n * (2*g)) (scale n * (2*h)) q ≤ scale n * (2*M) := by
   obtain ⟨w,good,win⟩ := dyadic n g h ok
   have b := Int.mul_le_mul_of_nonneg_left (base w good) (Int.le_of_lt (scale_pos n))
   have c := value_drift (initial (scale n) g h) q
   have first : (initial (scale n) g h).c + (initial (scale n) g h).d = scale n * (2*g) := by
     simp only [initial]
     rw [← Int.mul_add,show g+h+(g-h)=2*g by omega]
   have second : (initial (scale n) g h).c - (initial (scale n) g h).d = scale n * (2*h) := by
     simp only [initial]
     rw [← Int.mul_sub,show g+h-(g-h)=2*h by omega]
   rw [first,second] at c
   rw [show 2*M = M+M by omega,Int.mul_add]
   omega

open Lean.Grind
namespace Continuum
variable {T : Type} [IntModule T] [LE T] [LT T] [Std.IsLinearOrder T]
  [Std.LawfulOrderLT T] [OrderedAdd T] [Max T] [Std.LawfulOrderMax T]
set_option linter.unusedSectionVars false
set_option linter.unusedVariables false

theorem high (a b : T) : a ≤ max a b ∧ b ≤ max a b :=
  (Std.LawfulOrderSup.max_le_iff _ _ _).mp (Std.le_refl _)
theorem mx (a b : T) : max a b = a ∨ max a b = b := Std.max_eq_or
grind_pattern high => max a b
grind_pattern mx => max a b

def grow : Nat → T → T
 | 0, x => x
 | n+1, x => grow n x + grow n x

theorem grow_add (n : Nat) (x y : T) : grow n (x+y) = grow n x + grow n y := by
   induction n with
   | zero => rfl
   | succ n ih => simp only [grow,ih]; grind

theorem grow_sub (n : Nat) (x y : T) : grow n (x-y) = grow n x - grow n y := by
   induction n with
   | zero => rfl
   | succ n ih => simp only [grow,ih]; grind

theorem grow_le (n : Nat) {a b : T} (h : a ≤ b) : grow n a ≤ grow n b := by
   induction n with
   | zero => exact h
   | succ n ih => simp only [grow]; grind

theorem grow_max (n : Nat) (a b : T) : grow n (max a b) = max (grow n a) (grow n b) := by
   have h := high a b
   have x := grow_le n h.1
   have y := grow_le n h.2
   rcases mx a b with e|e <;> grind

/-- Последняя предпосылка верна на вещественной шкале. Удваивая любое
    положительное расстояние, можно превзойти заданное конечное число. -/
structure Lattice (T : Type) [IntModule T] [LE T] [LT T] where
   tick : Int → T
   add : ∀ a b, tick (a+b) = tick a + tick b
   order : ∀ a b, tick a ≤ tick b ↔ a ≤ b
   floor : ∀ x, ∃ k, tick k ≤ x ∧ x < tick (k+1)
   reach : ∀ a b : T, 0 < a → ∃ n, b < grow n a

variable (f : Lattice T)
theorem tick_zero : f.tick 0 = 0 := by
   have h := f.add 0 0
   rw [show (0:Int)+0 = 0 by decide] at h
   grind

theorem tick_sub (a b : Int) : f.tick (a-b) = f.tick a - f.tick b := by
   have e := f.add (a-b) b
   rw [show a-b+b = a by omega] at e
   grind

theorem tick_max (a b : Int) : f.tick (max a b) = max (f.tick a) (f.tick b) := by
   by_cases e : a ≤ b
   · have h := (f.order _ _).mpr e
     rw [Int.max_eq_right e]; grind
   · have h := (f.order b a).mpr (by omega)
     rw [Int.max_eq_left (show b ≤ a by omega)]; grind

theorem grow_tick (n : Nat) (x : Int) : grow n (f.tick x) = f.tick (scale n * x) := by
   induction n with
   | zero => rw [scale,Int.one_mul]; rfl
   | succ n ih => rw [grow,scale,Int.add_mul,f.add,ih]

def step (x p : T) := max (x-p) (p-x)

def score (g h : T) : List T → T
 | [] => 0
 | p::q => g-h + score (step g p) (step h p) q

theorem integer_score (a b : Int) (q : List Int) :
    score (f.tick a) (f.tick b) (q.map f.tick) = f.tick (drift a b q) := by
   induction q generalizing a b with
   | nil => exact (tick_zero f).symm
   | cons p q ih =>
     rw [List.map_cons,score,drift,f.add,← ih,tick_sub]
     simp only [step,gap,tick_max,tick_sub]

theorem grow_score (n : Nat) (a b : T) (q : List T) :
   grow n (score a b q) = score (grow n a) (grow n b) (q.map (grow n)) := by
   induction q generalizing a b with
   | nil =>
     simp only [List.map_nil,score]
     induction n with
     | zero => rfl
     | succ n ih => rw [grow]; grind
   | cons p q ih =>
     rw [List.map_cons,score,score,grow_add,grow_sub,ih]
     simp only [step,grow_max,grow_sub]

/-- Масштабная погрешность в конечной сумме. -/
def pad (unit e : T) : Nat → T
 | 0 => 0
 | n+1 => (e+e) + pad unit (e+unit) n

def Near (e a b : T) : Prop := a ≤ b+e ∧ b ≤ a+e

inductive Close (u : T) : List T → List T → Prop
 | nil : Close u [] []
 | cons {x y : T} {xs ys} (localBound : Near u x y) (tail : Close u xs ys) :
    Close u (x::xs) (y::ys)

theorem shift {u e x y p q : T} (a : Near e x y) (b : Near u p q) :
    Near (e+u) (step x p) (step y q) := by
   unfold Near step at *
   grind

theorem stability {u e g h a b : T} {xs ys : List T}
    (l : Near e g a) (r : Near e h b) (close : Close u xs ys) :
    score g h xs ≤ score a b ys + pad u e xs.length := by
   induction close generalizing e g h a b with
   | nil =>
     simp only [score,List.length_nil,pad]
     grind
   | @cons p q xs ys hp rest ih =>
     have v := ih (shift l hp) (shift r hp)
     unfold Near at l r
     simp only [score,List.length_cons,pad]
     grind

inductive Box (f : Lattice T) : List (Int × Int) → List T → Prop
 | nil : Box f [] []
 | cons {a b : Int} {x : T} {is xs} (lo : f.tick (2*a) ≤ x)
     (hi : x ≤ f.tick (2*b)) (tail : Box f is xs) : Box f ((a,b)::is) (x::xs)

theorem near_floor (x : T) (a b : Int) (lo : f.tick a ≤ x) (hi : x ≤ f.tick b) :
    ∃ k, a ≤ k ∧ k ≤ b ∧ Near (f.tick 1) x (f.tick k) := by
   obtain ⟨k,le,lt⟩ := f.floor x
   have p : 0 ≤ f.tick 1 := by rw [← tick_zero f]; exact (f.order _ _).mpr (by decide)
   have b' : k ≤ b := (f.order _ _).mp (Std.le_trans le hi)
   have a' : a ≤ k := by
     apply Classical.byContradiction; intro e
     have w := (f.order (k+1) a).mpr (by omega)
     grind
   rw [f.add] at lt
   exact ⟨k,a',b',by unfold Near; grind⟩

theorem approx {is : List (Int × Int)} {xs : List T} (box : Box f is xs) (n : Nat) :
    ∃ q, Fits (scale n) is q ∧ Close (f.tick 1) (xs.map (grow n)) (q.map f.tick) := by
   induction box with
   | nil => exact ⟨[],.nil,.nil⟩
   | @cons a b x is xs lo hi tail ih =>
     obtain ⟨qs,fit,close⟩ := ih
     have l := grow_le n lo
     have u := grow_le n hi
     rw [grow_tick] at l u
     obtain ⟨p,h1,h2,h3⟩ := near_floor f (grow n x) _ _ l u
     have eq (z : Int) : scale n * (2*z) = 2*(scale n*z) := by
        rw [show 2*z=z+z by omega,Int.mul_add]; omega
     rw [eq] at h1 h2
     exact ⟨p::qs,.cons h1 h2 fit,.cons h3 close⟩

theorem lifted {is : List (Int × Int)} {q : List Int} (ok : Fits 1 is q) :
    Box f is (q.map f.tick) := by
   induction ok with
   | nil => exact .nil
   | cons lo hi tail ih =>
     rw [Int.one_mul] at lo hi
     exact .cons ((f.order _ _).mpr lo) ((f.order _ _).mpr hi) ih

theorem scaled_guard (g h M : Int) {is : List (Int × Int)} {xs : List T}
    (base : ∀ w, Fits 1 is w → value (initial 1 g h) w ≤ M)
    (box : Box f is xs) (n : Nat) :
    grow n (score (f.tick (2*g)) (f.tick (2*h)) xs) ≤
      grow n (f.tick (2*M)) + pad (f.tick 1) 0 xs.length := by
   obtain ⟨q,fit,close⟩ := approx f box n
   have self (a : T) : Near 0 a a := by unfold Near; grind
   have e := stability (self (grow n (f.tick (2*g)))) (self (grow n (f.tick (2*h)))) close
   simp only [List.length_map,grow_tick,integer_score] at e
   have b := (f.order _ _).mpr (upper_fine n g h M base fit)
   rw [grow_score,grow_tick,grow_tick,grow_tick]
   grind

theorem transfer (g h M : Int) {is : List (Int × Int)} {xs : List T}
    (base : ∀ w, Fits 1 is w → value (initial 1 g h) w ≤ M)
    (box : Box f is xs) :
    score (f.tick (2*g)) (f.tick (2*h)) xs ≤ f.tick (2*M) := by
   apply Classical.byContradiction; intro e
   obtain ⟨n,exceed⟩ := f.reach (score (f.tick (2*g)) (f.tick (2*h)) xs - f.tick (2*M))
      (pad (f.tick 1) 0 xs.length) (by grind)
   rw [grow_sub] at exceed
   have h := scaled_guard f g h M base box n
   grind

theorem exact_grid (g h M : Int) (is : List (Int × Int)) :
    (∀ xs, Box f is xs → score (f.tick (2*g)) (f.tick (2*h)) xs ≤ f.tick (2*M)) ↔
    (∀ w, Fits 1 is w → value (initial 1 g h) w ≤ M) := by
   constructor
   · intro bound w ok
     have a := bound _ (lifted f ok)
     rw [integer_score,f.order] at a
     have b := value_drift (initial 1 g h) w
     simp only [initial,Int.one_mul] at b ⊢
     rw [show g+h+(g-h)=2*g by omega,show g+h-(g-h)=2*h by omega] at b
     omega
   · intro base xs box
     exact transfer f g h M base box

/-- Для любой конкретной последовательности есть не менее неблагоприятная
    последовательность на полусетке. Для каждой позиции сохраняется свой
    допустимый отрезок. -/
theorem dominates (g h : Int) {is : List (Int × Int)} {xs : List T}
    (box : Box f is xs) :
    ∃ w, Fits 1 is w ∧
       score (f.tick (2*g)) (f.tick (2*h)) xs ≤ f.tick (2*value (initial 1 g h) w) := by
   let x := score (f.tick (2*g)) (f.tick (2*h)) xs
   obtain ⟨k,le,lt⟩ := f.floor x
   have b : ∃ j : Int, f.tick j < x ∧ x ≤ f.tick (j+1) := by
     by_cases eq : f.tick k = x
     · have smaller : f.tick (k-1) < f.tick k := by
          have u := (f.order (k-1) k).mpr (by omega)
          have v : ¬ f.tick k ≤ f.tick (k-1) := fun h => by
             have := (f.order _ _).mp h
             omega
          grind
       refine ⟨k-1,by grind,?_⟩
       rw [show k-1+1=k by omega]
       grind
     · exact ⟨k,by grind,by grind⟩
   obtain ⟨j,l,u⟩ := b
   apply Classical.byContradiction
   intro none
   have bound (w : List Int) (ok : Fits 1 is w) : value (initial 1 g h) w ≤ j/2 := by
      by_cases good : value (initial 1 g h) w ≤ j/2
      · exact good
      have m := (f.order (j+1) (2*value (initial 1 g h) w)).mpr (by omega)
      exact False.elim (none ⟨w,ok,Std.le_trans u m⟩)
   have b' : x ≤ f.tick (2*(j/2)) := transfer f g h (j/2) bound box
   have m := (f.order (2*(j/2)) j).mpr (by omega)
   grind

/- Абсолютные времена в одном общем начале отсчёта. -/
variable [Min T] [Std.LawfulOrderMin T]

theorem low (a b : T) : min a b ≤ a ∧ min a b ≤ b :=
  (Std.LawfulOrderInf.le_min_iff _ _ _).mp (Std.le_refl _)
theorem mn (a b : T) : min a b = a ∨ min a b = b := Std.min_eq_or
grind_pattern low => min a b
grind_pattern mn => min a b

def weight (a : T) : Nat → T
 | 0 => 0
 | n+1 => a + weight a n

def startsSum (a b : T) : List T → T
 | [] => 0
 | p::q => a + startsSum (min (a+p) b) (max (a+p) b) q

theorem affine (a b c d : T) (xs : List T) :
   let delta := startsSum c d xs - startsSum a b xs
   delta + delta = weight (c+d-(a+b)) xs.length + score (b-a) (d-c) xs := by
   dsimp only
   induction xs generalizing a b c d with
   | nil => simp only [startsSum,List.length_nil,weight,score]; grind
   | cons p xs ih =>
     have shift (x y : T) :
         max (x+p) y - min (x+p) y = step (y-x) p ∧
         min (x+p) y + max (x+p) y = x+y+p := by unfold step; grind
     have s := ih (min (a+p) b) (max (a+p) b) (min (c+p) d) (max (c+p) d)
     rw [(shift a b).1,(shift c d).1,(shift a b).2,(shift c d).2,
         show c+d+p-(a+b+p) = c+d-(a+b) by grind] at s
     simp only [startsSum,List.length_cons,weight,score]
     grind

theorem same_length {is : List (Int × Int)} {xs : List T} (box : Box f is xs) :
   xs.length = is.length := by
   induction box with
   | nil => rfl
   | cons lo hi tail ih => simp only [List.length_cons,ih]

theorem worst_grid (a b c d : T) {g h : Int} {is : List (Int × Int)} {xs : List T}
    (first : b-a = f.tick (2*g)) (second : d-c = f.tick (2*h)) (box : Box f is xs) :
    ∃ w, Fits 1 is w ∧
       startsSum c d xs - startsSum a b xs ≤
       startsSum c d (w.map f.tick) - startsSum a b (w.map f.tick) := by
   obtain ⟨w,ok,win⟩ := dominates f g h box
   refine ⟨w,ok,?_⟩
   have i := value_drift (initial 1 g h) w
   have left : (initial 1 g h).c + (initial 1 g h).d = 2*g := by
      simp only [initial,Int.one_mul]; omega
   have right : (initial 1 g h).c - (initial 1 g h).d = 2*h := by
      simp only [initial,Int.one_mul]; omega
   rw [left,right] at i
   rw [i,← integer_score] at win
   have one := affine a b c d xs
   have two := affine a b c d (w.map f.tick)
   dsimp only at one two
   rw [first,second,same_length f box] at one
   rw [first,second,same_length f (lifted f ok)] at two
   grind

end Continuum

/-
  Пример с необходимостью половинного шага. Единица здесь 1/2 мс.
  Продолжение из шести работ с длительностями в интервале [1,2] мс.
-/
namespace Example
def grid (middle : Bool) : Nat → Int → Int → Int
 | 0,_,_ => 0
 | n+1,g,h =>
    let z := max (grid middle n (gap g 2) (gap h 2)) (grid middle n (gap g 4) (gap h 4))
    g-h + (if middle then max z (grid middle n (gap g 3) (gap h 3)) else z)

theorem grid_upper {middle : Bool} (g h : Int) {n : Nat} {q : List Int}
    (inside : Fits 1 (List.replicate n (1,2)) q)
    (mode : ∀ p ∈ q, p=2 ∨ p=4 ∨ middle=true) :
    drift g h q ≤ grid middle n g h := by
   induction n generalizing g h q with
   | zero =>
      rw [List.replicate_zero] at inside
      cases inside
      exact Int.le_refl _
   | succ n ih =>
      rw [List.replicate_succ] at inside
      cases inside with
      | @cons _ _ p _ qs lo hi tail =>
        have e := mode p (by simp)
        have b := ih (gap g p) (gap h p) tail (fun i hi => mode i (by simp [hi]))
        rw [drift,grid]
        have alts : p=2 ∨ p=3 ∨ p=4 := by omega
        rcases alts with rfl|rfl|rfl
        · cases middle <;> simp only [Bool.false_eq_true,ite_true,ite_false] <;> omega
        · have y : middle=true := by
            rcases e with e|e|e
            · contradiction
            · contradiction
            · exact e
          subst middle
          simp only [ite_true]; omega
        · cases middle <;> simp only [Bool.false_eq_true,ite_true,ite_false] <;> omega

set_option maxRecDepth 8192 in
set_option maxHeartbeats 1000000 in
theorem maxima : grid false 6 4 0 = 4 ∧ grid true 6 4 0 = 6 := by decide

theorem integer_upper {q : List Int} (inside : Fits 1 (List.replicate 6 (1,2)) q)
    (ends : ∀ p ∈ q, p=2 ∨ p=4) : drift 4 0 q ≤ 4 := by
   have h := grid_upper (middle:=false) 4 0 inside (fun p hp => (ends p hp).imp_right Or.inl)
   rw [maxima.1] at h
   exact h

theorem half_upper (w : List Int) (ok : Fits 1 (List.replicate 6 (1,2)) w) :
    value (initial 1 2 0) w ≤ 3 := by
   have b := grid_upper (middle:=true) 4 0 ok (by intros; simp)
   rw [maxima.2] at b
   have h := value_drift (initial 1 2 0) w
   change 2 * value (initial 1 2 0) w = drift 4 0 w at h
   omega

open Continuum
theorem all_times {T : Type} [IntModule T] [LE T] [LT T] [Std.IsLinearOrder T]
    [Std.LawfulOrderLT T] [OrderedAdd T] [Max T] [Std.LawfulOrderMax T]
    (f : Lattice T) {xs : List T} (box : Box f (List.replicate 6 (1,2)) xs) :
    score (f.tick 4) (f.tick 0) xs ≤ f.tick 6 :=
  transfer f 2 0 3 half_upper box

def starts (x y : Int) : List Int → List Int
 | [] => []
 | p::q => x :: starts (min (x+p) y) (max (x+p) y) q

def w : List Int := [3,3,2,4,2,2]
theorem admissible : Fits 1 (List.replicate 6 (1,2)) w := by
   unfold w
   simp only [List.replicate_succ,List.replicate_zero]
   repeat' first | exact .nil | apply Fits.cons <;> try decide

theorem witnesses :
    starts 0 2 [4,2,4] = [0,2,4] ∧ starts 0 2 [2,4,4] = [0,2,2] ∧
    drift 4 0 [2,2,2,2,2,2] = 4 ∧ drift 4 0 w = 6 ∧
    (starts 0 2 ([2,4,4]++w)).sum = (starts 0 2 ([4,2,4]++w)).sum + 1 := by decide

end Example

end HalfGrid
