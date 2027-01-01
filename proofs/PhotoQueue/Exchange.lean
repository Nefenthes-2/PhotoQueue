/-
Обмены в закрытой группе при любом числе одинаковых исполнителей.
Состояние — отсортированный список времён освобождения. Список заданий
содержит их длительности. Все они уже доступны, остановок нет.
Основные теоремы — terminal_two, terminal_one, monotone_cost, last_four,
exchange_charge, accumulated и single_attains.
Для adjacent_safe и last_four в записи x::y::r первые два процесса выделены.
У одного исполнителя действует обычное последовательное правило.
Lean 4.36.0, только Init. Единица времени произвольна.
-/
import Init
open Lean.Grind
namespace Exchange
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
def ins (u : T) : V → V
  | [] => [u]
  | a :: xs => min u a :: ins (max u a) xs

@[simp] theorem ins_len (a : T) (x : V) : (ins a x).length = x.length + 1 := by
  induction x generalizing a with
  | nil => rfl
  | cons b xs ih => simp [ins, ih]

theorem ordered_ins (u : T) (xs : V) :
    (ins u xs).Perm (u::xs) := by
  induction xs generalizing u with
  | nil => exact List.Perm.refl _
  | cons a xs ih =>
    rw [ins]
    apply (List.Perm.cons _ (ih _)).trans
    cases (Std.le_total (a:=u) (b:=a)) with
    | inl h => rw [show min u a = u by grind, show max u a = a by grind]
    | inr h =>
      rw [show min u a = a by grind, show max u a = u by grind]
      exact List.Perm.swap _ _ _

def Sorted (x : V) := List.Pairwise (fun a b => a ≤ b) x

theorem ins_sorted (u : T) {xs : V} (hs : Sorted xs) : Sorted (ins u xs) := by
  induction xs generalizing u with
  | nil => simp [ins, Sorted]
  | cons a xs ih =>
    obtain ⟨hl,hr⟩ := List.pairwise_cons.mp hs
    rw [ins]
    refine List.pairwise_cons.mpr ⟨?_,ih _ hr⟩
    intro b hb
    have hm := (ordered_ins _ _).mem_iff.mp hb
    rcases List.mem_cons.mp hm with he|he
    · grind
    · have h := hl b he
      grind

inductive Rel {α : Type} (R : α → α → Prop) : List α → List α → Prop where
  | nil : Rel R [] []
  | cons {x y : α} {xs ys} : R x y → Rel R xs ys → Rel R (x::xs) (y::ys)

abbrev VL := Rel (fun a b : T => a ≤ b)
theorem ins_mono {x y : V} (h : VL x y) {a b : T} (hab : a ≤ b) :
    VL (ins a x) (ins b y) := by
  induction h generalizing a b with
  | nil => exact .cons hab .nil
  | cons he _ ih =>
    simp only [ins]
    exact .cons (by grind) (ih (by grind))

theorem ins_id {a : T} {v : V} (hs : Sorted (a::v)) : ins a v = a::v := by
  induction v generalizing a with
  | nil => rfl
  | cons b vs ih =>
    obtain ⟨le,hh⟩ := List.pairwise_cons.mp hs
    have hab := le b (by simp)
    rw [ins, show min a b = a by grind, show max a b = b by grind, ih hh]

theorem val (x : V) : VL x x := by
  induction x with
  | nil => exact .nil
  | cons a xs ih => exact .cons (Std.le_refl _) ih

set_option maxHeartbeats 600000

/- Вставки коммутируют. S суммирует старты уже принятых заданий. -/
theorem ins_comm (a b : T) (xs : V) :
    ins a (ins b xs) = ins b (ins a xs) := by
  induction xs generalizing a b with
  | nil => simp only [ins]; grind
  | cons z zs ih =>
    simp only [ins]
    by_cases h : a ≤ z
    · by_cases g : b ≤ z
      · rw [show max b z=z by grind, show max a z=z by grind,
          show min b z=b by grind,show min a z=a by grind,show min b a=min a b by grind,
          show max b a=max a b by grind]
      · rw [show max b z=b by grind, show max a z=z by grind,
          show min b z=z by grind,show min a z=a by grind,show min b a=a by grind,
          show max b a=b by grind,show max a z=z by grind,ih]
    · by_cases g : b ≤ z
      · rw [show max b z=z by grind, show max a z=a by grind,
          show min b z=b by grind,show min a z=z by grind,show min a b=b by grind,
          show max a b=a by grind,show min b z=b by grind,show max b z=z by grind,ih]
      · rw [show max b z=b by grind, show max a z=a by grind,
          show min b z=z by grind,show min a z=z by grind,show max a z=a by grind,
          show min b z=z by grind,show max b z=b by grind,ih]

def S : V → V → T
 | _, [] => 0
 | [], _ :: _ => 0
 | x::xs, p::q => x + S (ins (x+p) xs) q

theorem S_mono {x y : V} (h : VL x y) (l : V) : S x l ≤ S y l := by
  induction l generalizing x y with
  | nil => simp [S]
  | cons p q ih =>
    cases h with
    | nil => exact Std.le_refl _
    | cons he hr =>
      simp only [S]
      exact OrderedAdd.add_le_add he (ih (ins_mono hr (OrderedAdd.add_le_add he (Std.le_refl _))))

theorem S_end (x : V) (q : V) (u v : T) :
    S x (q++[u]) = S x (q++[v]) := by
  induction q generalizing x with
  | nil => cases x <;> simp [S]
  | cons w q ih =>
    cases x with
    | nil => rfl
    | cons a xs => simp only [List.cons_append,S,ih]

theorem S_lip_end (x : V) (q : V) {u v : T} (hu : u ≤ v) (z : T) :
    S x (q++[v,z]) ≤ S x (q++[u,z]) + (v-u) := by
  induction q generalizing x with
  | nil =>
    cases x with
    | nil => simp only [List.nil_append,S]; grind
    | cons a xs => cases xs <;> simp only [List.nil_append,S,ins] <;> grind
  | cons w q ih =>
    cases x with
    | nil => simp only [List.cons_append,S]; grind
    | cons a xs =>
      simp only [List.cons_append,S]
      have h := ih (ins (a+w) xs)
      grind

theorem S_lip_front {x : V} {a b d e : T} (hl : b ≤ a) (hv : d ≤ e)
    (q : V) (z : T) :
    S (ins b x) (q++[e,z]) ≤ S (ins a x) (q++[d,z]) + (e-d) := by
  exact Std.le_trans (S_mono (ins_mono (val x) hl) _) (S_lip_end _ _ hv z)

theorem ins_all {l : V} {b u a : T} (h : ∀ i ∈ l, b ≤ i + u) (ha : b ≤ a + u) :
    ∀ i ∈ ins a l, b ≤ i + u := by
  intro i hi
  rcases List.mem_cons.mp ((ordered_ins _ _).mem_iff.mp hi) with rfl|hin
  · exact ha
  · exact h _ hin

/- Между двумя обмениваемыми заданиями разрешена любая последовательность q. -/
theorem terminal_start (r : V) {a b u v : T} (ab : b ≤ a) (hu : 0 ≤ u) (bal : a+u=b+v)
    (floor : ∀ i ∈ r, b ≤ i+u) (z : T) : S (ins b r) [v,z] ≤ S (ins a r) [u,z] := by
  cases r with
  | nil => simp only [S,ins]; grind
  | cons x xs =>
    have hb := floor x (by simp)
    clear floor
    cases xs with
    | nil => simp only [S,ins]; grind
    | cons y ys =>
      simp only [S,ins]
      by_cases h : x ≤ b
      · grind
      · by_cases h' : x ≤ a
        · grind
        · grind

theorem terminal_aux (q r : V) (hs : Sorted r) {a b u v : T} (ab : b ≤ a) (hu : 0 ≤ u) (bal : a+u=b+v)
    (floor : ∀ i ∈ r, b ≤ i+u) (pos : ∀ i ∈ q, 0 ≤ i) (z : T) :
    S (ins b r) (q++[v,z]) ≤ S (ins a r) (q++[u,z]) := by
  induction q generalizing a b r u v with
  | nil => exact terminal_start r ab hu bal floor z
  | cons w q ih =>
    have hw := pos w (by simp)
    have hq : ∀ i ∈ q, 0 ≤ i := fun i hi => pos _ (by simp [hi])
    clear pos
    cases r with
    | nil =>
      simp only [List.cons_append,S,ins]
      have h := S_lip_front (x:=[]) (a:=a+w) (b:=b+w) (d:=u) (e:=v) (by grind) (by grind) q z
      simp only [ins] at h
      grind
    | cons x xs =>
      have hx := floor x (by simp)
      have hr : ∀ i ∈ xs, b ≤ i+u := fun i hi => floor _ (by simp [hi])
      clear floor
      by_cases h : x ≤ b
      · simp only [List.cons_append,ins,S]
        rw [show min b x=x by grind, show min a x=x by grind,show max a x=a by grind,show max b x=b by grind,
          ins_comm (x+w) b,ins_comm (x+w) a]
        exact OrderedAdd.add_le_add (Std.le_refl _) (ih _ (ins_sorted _ (List.pairwise_cons.mp hs).2) ab hu bal (ins_all hr (by grind)) hq)
      · by_cases hx' : a ≤ x
        · simp only [List.cons_append,ins,S]
          rw [show min b x=b by grind, show min a x=a by grind,show max a x=x by grind,show max b x=x by grind]
          have h1 := S_lip_front (x:=ins x xs) (a:=a+w) (b:=b+w) (d:=u) (e:=v)
             (by grind) (by grind) q z
          grind
        · have step := S_lip_front (x:=ins x xs) (a:=x+w) (b:=b+w) (d:=a+u-x) (e:=v)
             (by grind) (by grind) q z
          have hrx : ∀ i ∈ xs, x ≤ i+u := by
            intro i hi
            have le := (List.pairwise_cons.mp hs).1 i hi
            grind
          have step' := ih (ins (x+w) xs) (ins_sorted _ (List.pairwise_cons.mp hs).2) (a:=a) (b:=x) (u:=u) (v:=a+u-x)
            (by grind) hu (by grind) (ins_all hrx (by grind)) hq
          simp only [List.cons_append,ins,S]
          rw [show min b x=b by grind,show min a x=x by grind,show max a x=a by grind,show max b x=x by grind,
              ins_comm (x+w) a]
          rw [ins_comm (x+w) x] at step
          grind

/- terminal_two и terminal_one относятся к предпоследнему и последнему местам. -/
theorem terminal_two {x a b : T} (r q : V) (hs : Sorted (x::r)) (hb : 0 ≤ b) (ab : b ≤ a)
    (pos : ∀ i ∈ q, 0 ≤ i) (z : T) :
    S (x::r) (b::(q++[a,z])) ≤ S (x::r) (a::(q++[b,z])) := by
  obtain ⟨floor,hr⟩ := List.pairwise_cons.mp hs
  rw [S,S]
  apply OrderedAdd.add_le_add (Std.le_refl _)
  apply terminal_aux q r hr (by grind) hb (by grind) _ pos
  intro i hi
  have := floor i hi
  grind

theorem terminal_one {x a b : T} (r q : V) (ab : b ≤ a) :
    S (x::r) (b::(q++[a])) ≤ S (x::r) (a::(q++[b])) := by
  rw [S,S,S_end _ q a b]
  exact OrderedAdd.add_le_add (Std.le_refl _)
    (S_mono (ins_mono (val _) (OrderedAdd.add_le_add (Std.le_refl _) ab)) _)

theorem terminal_counter :
    S ([0,2] : List Int) [2,4,1,1,1] = 11 ∧
    S ([0,2] : List Int) [1,4,2,1,1] = 12 := by decide

theorem terminal_four :
    S ([0,2] : List Int) [10,11,1,7] = 23 ∧
    S ([0,2] : List Int) [1,11,10,7] = 15 := by decide

theorem last_delayed :
    S ([0,2] : List Int) [10,11,1,7] - S [0,2] [10,11,1] = 11 ∧
    S ([0,2] : List Int) [1,11,10,7] - S [0,2] [1,11,10] = 12 := by decide

/- front сравнивает суммы первых j координат для каждого j. -/
def initSum : Nat → V → T
 | 0, _ => 0
 | _+1, [] => 0
 | j+1, a::xs => a+initSum j xs

theorem init_lower {cs : V} {c : T} (h : ∀ i ∈ cs, c ≤ i)
    (r : Nat) (hr : r ≤ cs.length) :
    initSum r (c::cs) ≤ initSum r cs := by
   induction r generalizing cs with
   | zero => exact Std.le_refl _
   | succ r ih =>
     cases cs with
     | nil => simp at hr
     | cons x xs =>
       simp only [List.length_cons] at hr
       have head := h x (by simp)
       have o := ih (cs:=xs) (fun i hi => h i (by simp [hi])) (by omega)
       rw [initSum,initSum]
       cases r <;> simp only [initSum] at o ⊢ <;> grind
theorem pieces {x : V} (hs : Sorted x) (t : T) (j : Nat) (hj : j ≤ x.length) :
    initSum (j+1) (ins t x) ≤ t + initSum j x ∧
    (j+1 ≤ x.length → initSum (j+1) (ins t x) ≤ initSum (j+1) x) ∧
    (initSum (j+1) (ins t x) = t + initSum j x ∨
      j+1 ≤ x.length ∧ initSum (j+1) (ins t x) = initSum (j+1) x) := by
   induction x generalizing j with
   | nil =>
     have : j = 0 := by simpa using hj
     subst j
     simp [ins,initSum]
   | cons a xs ih =>
     obtain ⟨le,hr⟩ := List.pairwise_cons.mp hs
     by_cases h : t ≤ a
     · rw [ins, show min t a=t by grind, show max t a=a by grind,ins_id hs]
       simp only [initSum]
       have lower := init_lower le j
       rw [List.length_cons]
       grind
     · rw [ins,show min t a=a by grind,show max t a=t by grind]
       simp only [List.length_cons] at hj ⊢
       cases j with
       | zero => simp only [initSum]; grind
       | succ j =>
         have rest := ih hr j (by omega)
         simp only [initSum]
         grind

def front (x y : V) := ∀ j, j ≤ x.length → initSum j x ≤ initSum j y

theorem insert_front {x y : V} (sx : Sorted x) (sy : Sorted y)
    (len : x.length=y.length) (h : front x y) (t : T) :
    front (ins t x) (ins t y) := by
  intro j hj
  cases j with
  | zero => exact Std.le_refl _
  | succ j =>
    rw [ins_len] at hj
    have le : j ≤ x.length := by omega
    obtain ⟨a,b,_⟩ := pieces sx t _ le
    have comp := h j le
    rcases (pieces sy t j (by omega)).2.2 with he | ⟨l,he⟩
    · grind
    · have h' := h _ (show j+1 ≤ x.length by omega)
      grind

theorem two_front {x : V} (hs : Sorted x)
    {a b d e : T} (bal : a+b=d+e) (mi : min a b ≤ min d e) :
    front (ins a (ins b x)) (ins d (ins e x)) := by
  induction x with
  | nil =>
    intro j hj
    simp only [ins_len,List.length_nil] at hj
    match j with
    | 0 => exact Std.le_refl _
    | 1 | 2 => simp only [initSum,ins]; grind
    | _+3 => omega
  | cons w x ih =>
    have hw := List.pairwise_cons.mp hs
    have hr := ih hw.2
    have use := insert_front (ins_sorted a (ins_sorted b hw.2)) (ins_sorted d (ins_sorted e hw.2)) (by simp) hr w
    rw [← ins_id hs,ins_comm b w,ins_comm a w,ins_comm e w,ins_comm d w]
    exact use

/- Сумма стартов выражается через начальные свободные места и завершения заданий. -/
def useSlots : V → V → T
 | _, [] => 0
 | [], _ :: _ => 0
 | x::xs, c::cs => x + useSlots (ins c xs) cs

def early (t : T) : V → Prop
 | [] => True
 | [_] => True
 | c::d::cs => t ≤ c ∧ early t (d::cs)

def inOrder : V → Prop
 | [] => True
 | c::cs => early c cs ∧ inOrder cs

theorem cheaper_front {cs : V} {c : T} (h : early c cs)
    (r : Nat) (hr : r < cs.length) :
    initSum r (c::cs) ≤ initSum r cs := by
   induction r generalizing cs with
   | zero => exact Std.le_refl _
   | succ r ih =>
     match cs with
     | [] => simp at hr
     | [_] => simp at hr
     | x::y::xs =>
       simp only [List.length_cons] at hr
       rw [early] at h
       have o := ih h.2 (by simp; omega)
       simp only [initSum]
       cases r <;> simp only [initSum] at o ⊢ <;> grind

theorem slot_hi (f x : V) (hs : Sorted x) (j r : Nat)
    (len : f.length=j+1+r) (n : j+1 ≤ x.length) :
    useSlots x f ≤ initSum (j+1) x + initSum r f := by
  induction f generalizing x j r with
  | nil => simp at len; omega
  | cons c cs ih =>
    match x with
    | [] => simp at n
    | w::xs =>
      have hr := (List.pairwise_cons.mp hs).2
      simp only [List.length_cons] at n len
      rw [useSlots,initSum]
      cases r with
      | zero =>
        cases j with
        | zero =>
          have he : cs = [] := by apply List.length_eq_zero_iff.mp; omega
          subst cs
          simp [useSlots,initSum]; grind
        | succ j =>
          have upper := ih (ins c xs) (ins_sorted _ hr) j 0 (by omega) (by simp; omega)
          have p := (pieces hr c j (by omega)).2.1 (by omega)
          simp only [initSum] at upper ⊢
          grind
      | succ r =>
        have upper := ih (ins c xs) (ins_sorted _ hr) j r (by omega) (by simp; omega)
        have p := (pieces hr c j (by omega)).1
        rw [initSum]
        grind

theorem slot_lo (f x : V) (hs : Sorted x) (nx : 0 < x.length)
    (nf : 0 < f.length) (good : inOrder f) :
    ∃ j r : Nat, f.length=j+1+r ∧ j+1 ≤ x.length ∧
       initSum (j+1) x + initSum r f ≤ useSlots x f := by
  induction f generalizing x with
  | nil => simp at nf
  | cons c cs ih =>
    match x with
    | [] => simp at nx
    | w::xs =>
      have hr := (List.pairwise_cons.mp hs).2
      rw [inOrder] at good
      by_cases empty : cs=[]
      · subst cs
        exact ⟨0,0,by simp,by simp,by simp [initSum,useSlots]; grind⟩
      obtain ⟨j,r,len,n,h⟩ := ih (ins c xs) (ins_sorted _ hr) (by simp) (by simpa using List.length_pos_iff.mpr empty) good.2
      rw [ins_len] at n
      rcases (pieces hr c j (by omega)).2.2 with he | ⟨le,he⟩
      · refine ⟨j,r+1,by simp only [List.length_cons]; omega,by simp only [List.length_cons]; omega,?_⟩
        rw [initSum,initSum,useSlots]
        grind
      · have comp := cheaper_front good.1 r (by omega)
        refine ⟨j+1,r,by simp only [List.length_cons]; omega,by simp only [List.length_cons]; omega,?_⟩
        rw [initSum,useSlots]
        grind

/- В inOrder не учитывается последняя длительность. Сравнение ведётся для каждого префикса. -/
def departures : V → V → V
 | _, [] => []
 | [], _ :: _ => []
 | x::xs, p::q => (x+p) :: departures (ins (x+p) xs) q

theorem dep_len {x : V} (nx : 0 < x.length) (q : V) :
    (departures x q).length=q.length := by
   induction q generalizing x with
   | nil => simp [departures]
   | cons p q ih =>
      match x with
      | [] => simp at nx
      | w::xs => rw [departures,List.length_cons,ih (by simp),List.length_cons]

theorem cutSlots (x q : V) (n : Nat) :
    useSlots x ((departures x q).take n) = S x (q.take n) := by
  induction n generalizing x q with
  | zero => simp [useSlots,S]
  | succ n ih =>
    cases x <;> cases q <;> simp only [departures,List.take_succ_cons,List.take_nil,useSlots,S,ih]

theorem cutSum {x : V} (nx : 0 < x.length) (q : V) (n : Nat) :
    initSum n (departures x q) = S x (q.take n) + initSum n q := by
  induction n generalizing x q with
  | zero => simp only [List.take_zero,S,initSum]; grind
  | succ n ih =>
    match x,q with
    | [],_ => simp at nx
    | _::_,[] => simp only [departures,List.take_nil,S,initSum]; grind
    | w::xs,p::q =>
       simp only [departures,List.take_succ_cons,initSum,S]
       rw [ih (by simp)]
       grind

theorem cutInit {r n : Nat} (h : r ≤ n) (x : V) :
    initSum r (x.take n) = initSum r x := by
  induction r generalizing n x with
  | zero => rfl
  | succ r ih =>
    cases n with
    | zero => omega
    | succ n => cases x <;> simp only [initSum,List.take_nil,List.take_succ_cons,ih (show r ≤ n by omega)]

theorem early_take {t : T} (x : V) (n : Nat) (h : early t x) : early t (x.take n) := by
  induction n generalizing x with
  | zero => simp [early]
  | succ n ih =>
    match x with
    | [] => simp [early]
    | [_] => simp [early]
    | a::b::xs =>
      rw [early] at h
      have k := ih _ h.2
      cases n with
      | zero => simp [early]
      | succ n => exact ⟨h.1,k⟩

theorem order_take (x : V) (n : Nat) (h : inOrder x) : inOrder (x.take n) := by
  induction n generalizing x with
  | zero => simp [inOrder]
  | succ n ih =>
    match x with
    | [] => simp [inOrder]
    | a::xs =>
      rw [inOrder] at h
      rw [List.take_succ_cons,inOrder]
      exact ⟨early_take _ _ h.1, ih _ h.2⟩

theorem prefix_cost {x y u v : V} (sx : Sorted x) (sy : Sorted y)
    (len : x.length=y.length) (n : 0 < x.length) (xy : front x y)
    (e : u.length=v.length) (uv : front u v) (good : inOrder (departures y v))
    (k : Nat) (h : k ≤ u.length) :
    S x (u.take k) ≤ S y (v.take k) := by
  induction k using Nat.strongRecOn with
  | ind k ih =>
    by_cases zero : k=0
    · simp [zero,S]
    have ny : 0 < y.length := by omega
    have lf : ((departures x u).take k).length=k := by rw [List.length_take,dep_len n]; omega
    have lg : ((departures y v).take k).length=k := by rw [List.length_take,dep_len ny]; omega
    obtain ⟨j,r,ke,hj,hlo⟩ := slot_lo _ _ sy ny (by omega) (order_take _ k good)
    have hx : j+1 ≤ x.length := by omega
    have hhi := slot_hi ((departures x u).take k) x sx j r (by omega) hx
    have hrec := ih r (by omega) (by omega)
    have uv' := uv r (by omega)
    have cp := xy _ hx
    have rk : r ≤ k := by omega
    rw [cutSlots,cutInit rk,cutSum n] at hhi
    rw [cutSlots,cutInit rk,cutSum ny] at hlo
    grind

theorem monotone_cost {x y u v : V} (sx : Sorted x) (sy : Sorted y)
    (len : x.length=y.length) (n : 0 < x.length) (xy : front x y)
    (e : u.length=v.length) (uv : front u v) (good : inOrder (departures y v)) :
    S x u ≤ S y v := by
  have cmp := prefix_cost sx sy len n xy e uv good u.length (by omega)
  rw [List.take_length,List.take_of_length_le (by omega)] at cmp
  exact cmp

/- Порядок завершения проверяется для хвоста исходного плана. -/
theorem adjacent_safe {x y a b : T} (r q : V) (hs : Sorted r) (hxy : x ≤ y) (hb : 0 ≤ b) (ab : b ≤ a)
    (good : inOrder (departures (ins (min (x+a) y+b) (ins (max (x+a) y) r)) q)) :
    S (x::y::r) (b::a::q) ≤ S (x::y::r) (a::b::q) := by
   have h : min (x+b) y ≤ min (x+a) y := by grind
   simp only [S,ins]
   apply OrderedAdd.add_le_add (Std.le_refl _)
   apply OrderedAdd.add_le_add h
   apply monotone_cost (ins_sorted _ (ins_sorted _ hs)) (ins_sorted _ (ins_sorted _ hs))
      (by simp) (by simp) _ rfl (fun _ _ => Std.le_refl _) good
   apply two_front hs
   · grind
   · grind

theorem short_order {q : V} (h : q.length ≤ 2) : inOrder q := by
  match q with
  | [] => trivial
  | [_] => exact ⟨trivial,trivial⟩
  | [_,_] => exact ⟨trivial,trivial,trivial⟩
  | _::_::_::_ => simp at h

theorem last_four {a b x y : T} (hb : 0 ≤ b) (ab : b ≤ a) (p z : T) (r : V) (hs : Sorted r) (hxy : x ≤ y) :
    S (x::y::r) [b,a,p,z] ≤ S (x::y::r) [a,b,p,z] := by
   apply adjacent_safe r [p,z] hs hxy hb ab
   apply short_order
   rw [dep_len (by simp)]
   simp

theorem five_counter :
    S ([0,1] : List Int) [2,1,3,1,1] < S [0,1] [1,2,3,1,1] := by decide

/- Плата за пересекающиеся интервалы равна расстоянию между позициями, умноженному на положительную часть ошибки порядка. -/
def mass : V → T
  | [] => 0
  | x :: xs => x + mass xs

theorem mass_ins (v : T) (x : V) : mass (ins v x) = v + mass x := by
   induction x generalizing v with
   | nil => simp only [ins,mass]
   | cons w x ih => rw [ins,mass,mass,ih]; grind

theorem more_mass {x y : V} (h : VL x y) : mass x ≤ mass y := by
   induction h with
   | nil => exact Std.le_refl _
   | cons h _ ih => exact OrderedAdd.add_le_add h ih

def multiple (d : T) : Nat → T
   | 0 => 0
   | k+1 => d + multiple d k

theorem cost_mono {a b : T} (h : a ≤ b) (n : Nat) :
    multiple a n ≤ multiple b n := by
   induction n with
   | zero => exact Std.le_refl _
   | succ k ih => exact OrderedAdd.add_le_add h ih

theorem no_cost (n : Nat) : multiple (0:T) n = 0 := by
   induction n with
   | zero => rfl
   | succ k ih => rw [multiple,ih]; grind

theorem end_cost {x y : V} {a b : T} (h : VL x y)
    (diff : mass y - mass x = a-b) (endJobs : V) (short : endJobs.length ≤ 1) :
    S y (b::endJobs) - S x (a::endJobs) ≤ a-b := by
   cases h with
   | nil => simp only [mass,S] at *; grind
   | @cons l r ls rs le more =>
     have rest := more_mass more
     rw [mass,mass] at diff
     match endJobs with
     | [] => simp only [S]; grind
     | [z] =>
       cases more with
       | nil =>
         simp only [mass,ins,S] at *
         grind
       | @cons u v us vs h tail =>
         have ord := more_mass tail
         simp only [mass,ins,S] at *
         grind
     | _::_::_ => simp at short

theorem remaining_cost {x y : V} {a b : T} (h : VL x y)
    (diff : mass y - mass x = a-b) (q e : V) (short : e.length ≤ 1) :
    S y (q++(b::e)) - S x (q++(a::e)) ≤ multiple (a-b) (q.length+1) := by
  induction q generalizing x y with
  | nil =>
    have h' := end_cost h diff _ short
    simp only [List.nil_append,List.length_nil,multiple]
    grind
  | cons w q ih =>
    cases h with
    | nil =>
      simp only [mass] at diff
      rw [← diff,show (0:T)-0=0 by grind,no_cost]
      simp only [List.cons_append,S]; grind
    | @cons l r ls rs le more =>
      have rest := more_mass more
      rw [mass,mass] at diff
      have hh := ins_mono more (OrderedAdd.add_le_add le (Std.le_refl w))
      have preserved : mass (ins (r+w) rs) - mass (ins (l+w) ls) = a-b := by
        rw [mass_ins,mass_ins]; grind
      have hnext := ih hh preserved
      rw [List.cons_append,List.cons_append,S,S,List.length_cons,multiple]
      grind

theorem exchange_upper {x a b : T} (r q e : V) (ba : b ≤ a) (short : e.length ≤ 1) :
    S (x::r) (a::(q++(b::e))) - S (x::r) (b::(q++(a::e))) ≤ multiple (a-b) (q.length+1) := by
  have cmp := ins_mono (val r) (OrderedAdd.add_le_add (Std.le_refl x) ba)
  have diff : mass (ins (x+a) r) - mass (ins (x+b) r) = a-b := by
    rw [mass_ins,mass_ins]; grind
  have h := remaining_cost cmp diff q e short
  rw [S,S]; grind

theorem exchange_charge {x a b lo hi : T} (r q e : V) (sorted : Sorted (x::r))
    (hb : 0 ≤ b) (pos : ∀ i ∈ q, 0 ≤ i) (short : e.length ≤ 1)
    (lower : lo ≤ a) (upper : b ≤ hi) :
    S (x::r) (b::(q++(a::e))) - S (x::r) (a::(q++(b::e))) ≤
       multiple (max 0 (hi-lo)) (q.length+1) := by
   by_cases good : b ≤ a
   · have zero := cost_mono (show (0:T) ≤ max 0 (hi-lo) by grind) (q.length+1)
     rw [no_cost] at zero
     match e with
     | [] =>
       have cmp := terminal_one (x:=x) r q good
       grind
     | [z] =>
       have cmp := terminal_two r q sorted hb good pos z
       grind
     | _::_::_ => simp at short
   · exact Std.le_trans (exchange_upper r q e (by grind) short)
       (cost_mono (by grind) _)

theorem charge_tight :
    S ([0,50] : List Int) [5,4,1,2,3] - S [0,50] [2,4,1,5,3] = multiple 3 3 := by decide

/-
  Обобщаем сумму допустимых потерь на последовательность обменов.
  При take сохраняется текущий порядок. При swap новый остаток уже содержит
  отложенное задание a в позиции, ранее занятой заданием b.
-/
inductive Trading : V → V → V → T → Prop
 | done (s : V) : Trading s [] [] 0
 | take {x a : T} {r q l : V} {c : T} (more : Trading (ins (x+a) r) q l c) :
      Trading (x::r) (a::q) (a::l) c
 | swap {x a b lo hi : T} {r q e l : V} {c : T}
      (sorted : Sorted (x::r)) (hb : 0 ≤ b) (pos : ∀ i ∈ q, 0 ≤ i) (short : e.length ≤ 1)
      (lower : lo ≤ a) (upper : b ≤ hi)
      (more : Trading (ins (x+b) r) (q++(a::e)) l c) :
      Trading (x::r) (a::(q++(b::e))) (b::l) (multiple (max 0 (hi-lo)) (q.length+1) + c)

theorem accumulated {s f l : V} {c : T} (moves : Trading s f l c) :
    S s l - S s f ≤ c := by
   induction moves with
   | done => grind
   | take more ih => rw [S,S]; grind
   | @swap x a b lo hi r q e l c sorted hb pos short lower upper more ih =>
     have pay := exchange_charge r q e sorted hb pos short lower upper
     rw [S] at pay
     rw [S]
     grind

theorem error_fee {a b lo hi : T} (k : Nat) :
    multiple (max 0 (b-a)) k ≤ multiple (max 0 (hi-lo)) k +
        multiple (max 0 (b-hi) + max 0 (lo-a)) k := by
  induction k with
  | zero => simp only [multiple]; grind
  | succ k ih => simp only [multiple]; grind

/- Список исполненных работ сохраняется. На одном процессе оценка достигается для любого расстояния. -/
theorem trade_perm {s f l : V} {c : T} (moves : Trading s f l c) : l.Perm f := by
   induction moves with
   | done => exact List.Perm.refl _
   | take more ih => exact List.Perm.cons _ ih
   | @swap x a b lo hi r q e l c sorted hb pos short lower upper more ih =>
     have h1 := List.Perm.cons b (ih.trans (List.perm_middle (a:=a) (l₁:=q) (l₂:=e)))
     have h2 := List.Perm.swap a b (q++e)
     have h3 := List.Perm.cons a (List.perm_middle (a:=b) (l₁:=q) (l₂:=e)).symm
     exact (h1.trans h2).trans h3

theorem single_exact (q e : V) (x y a b : T) (bal : x+b=y+a) :
    S [x] (q++(b::e)) - S [y] (q++(a::e)) = multiple (x-y) (q.length+1) := by
   induction q generalizing x y with
   | nil =>
     simp only [List.nil_append,S,ins,List.length_nil,multiple,bal]
     grind
   | cons w q ih =>
     have h := ih (x+w) (y+w) (by grind)
     rw [show x+w-(y+w)=x-y by grind] at h
     rw [List.cons_append,List.cons_append,S,S,ins,ins,List.length_cons,multiple]
     grind

theorem single_attains (q e : V) (x a b : T) :
    S [x] (a::(q++(b::e))) - S [x] (b::(q++(a::e))) = multiple (a-b) (q.length+1) := by
   have h := single_exact q e (x+a) (x+b) a b (by grind)
   rw [show x+a-(x+b)=a-b by grind] at h
   rw [S,S,ins,ins]
   grind

end Exchange
